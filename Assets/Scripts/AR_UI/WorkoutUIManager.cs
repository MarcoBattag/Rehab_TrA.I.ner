using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RehabTrainer.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace RehabTrainer.AR_UI
{
    /// <summary>
    /// Manages the complete Rehab TrA.I.ner UI flow:
    /// - First-access Onboarding (Gender, Camera, Notifications, Body Areas)
    /// - Home Menu with Weekly Goal progress & Streak widget ("Scegli Esercizio", "Risultati", "Profilo", "Impostazioni")
    /// - Exercise Selection with muscle/difficulty badges, personalized recommendations & Circuit Builder
    /// - Exercise Setup (Reps, Sets, Rest) & Circuit Setup (multi-exercise playlist)
    /// - Active Workout HUD (Ready + 5s Countdown, Guide '?' 360° modal, Rotate 90°, Rep punch FX, Match bar, Rest timer)
    /// - Summary Panel with VAS Pain Check-in (0-10)
    /// - Results History with Aggregate Stats & Exercise Filter
    /// - Profile & Settings Panels
    /// </summary>
    public class WorkoutUIManager : MonoBehaviour
    {
        private const string HistoryPrefsKey = "RehabTrainer_SessionHistory_v1";
        private const string SavedCircuitsPrefsKey = "RehabTrainer_SavedCircuits_v1";
        private const string PrefShowCorrectionBanner = "RehabTrainer_ShowCorrectionBanner";
        private const string PrefAudioFeedback = "RehabTrainer_AudioFeedback";
        private const string PrefShowGhostAvatar = "RehabTrainer_ShowGhostAvatar_v3";
        private const string PrefShowSkeleton = "RehabTrainer_ShowSkeleton";
        private const string PrefUseFrontCamera = "RehabTrainer_UseFrontCamera";
        private const string PrefGhostSpeed = "RehabTrainer_GhostSpeed";
        private const string PrefGreenThreshold = "RehabTrainer_GreenThreshold";

        [Serializable]
        public struct ExerciseButtonBinding
        {
            public ExerciseType exercise;
            public Button button;
            public Image background;
            public GameObject recommendedStarIcon;
        }

        [Serializable]
        public struct CircuitItem
        {
            public ExerciseType exercise;
            public int reps;
        }

        [Serializable]
        public class SavedCircuitData
        {
            public string id;
            public string name;
            public List<CircuitItem> items = new List<CircuitItem>();
            public int rounds = 3;
            public int restBetweenExercises = 20;
            public int restBetweenRounds = 60;
        }

        [Serializable]
        private class SavedCircuitsWrapper
        {
            public List<SavedCircuitData> circuits = new List<SavedCircuitData>();
        }

        [Serializable]
        public struct CircuitExerciseChipBinding
        {
            public ExerciseType exercise;
            public Button button;
            public Image background;
            public TMP_Text label;
        }

        [Serializable]
        public struct ResultsFilterBinding
        {
            public string filterKey; // Empty = All
            public Button button;
            public Image background;
            public TMP_Text label;
        }

        [Serializable]
        public class WorkoutSessionRecord
        {
            public string exerciseName;
            public int reps;
            public int holdSeconds;
            public int completedSets;
            public int totalSets;
            public float durationSeconds;
            public float avgMatchPercent;
            public int correctionCount;
            public int painScore = -1; // 0..10 VAS (-1 = not recorded)
            public string timestamp;
            public string isoDate;     // yyyy-MM-dd for weekly goal & streak
        }

        [Serializable]
        private class SessionHistoryWrapper
        {
            public List<WorkoutSessionRecord> sessions = new List<WorkoutSessionRecord>();
        }

        public enum UIState
        {
            Home,
            ExerciseSelect,
            ExerciseSetup,
            CircuitStep,
            CircuitConfig,
            SavedCircuits,
            Profile,
            Results,
            Settings,
            Workout,
            Summary
        }

        public enum WorkoutPhase
        {
            Ready,
            Countdown,
            Active,
            Rest
        }

        [Header("Onboarding, FX & Profile")]
        [SerializeField] private OnboardingManager onboardingManager;
        [SerializeField] private UIAnimationFX animationFX;

        [Header("Panels")]
        [SerializeField] private GameObject homePanel;
        [SerializeField] private GameObject exerciseSelectPanel;
        [SerializeField] private GameObject exerciseSetupPanel;
        [SerializeField] private GameObject circuitStepPanel;
        [SerializeField] private GameObject circuitConfigPanel;
        [SerializeField] private GameObject savedCircuitsPanel;
        [SerializeField] private GameObject profilePanel;
        [SerializeField] private GameObject resultsPanel;
        [SerializeField] private GameObject settingsPanel;
        [SerializeField] private GameObject workoutPanel;
        [SerializeField] private GameObject summaryPanel;

        [Header("Home Panel Controls")]
        [SerializeField] private TMP_Text homeWeeklyGoalText;
        [SerializeField] private Image homeWeeklyGoalBarFill;
        [SerializeField] private TMP_Text homeStreakText;
        [SerializeField] private Button homeChooseExerciseButton;
        [SerializeField] private Button homeResultsButton;
        [SerializeField] private Button homeProfileButton;
        [SerializeField] private Button homeSettingsButton;

        [Header("Exercise Select Panel Controls")]
        [SerializeField] private ExerciseButtonBinding[] exerciseButtons;
        [SerializeField] private Button openCircuitSetupButton;
        [SerializeField] private Button openSavedCircuitsButton;
        [SerializeField] private Button exerciseConfirmButton;
        [SerializeField] private TMP_Text exerciseConfirmButtonText;
        [SerializeField] private Button exerciseSelectBackButton;

        [Header("Exercise Setup Panel Controls")]
        [SerializeField] private TMP_Text setupExerciseTitleText;
        [SerializeField] private TMP_Text setupRepsValueText;
        [SerializeField] private Button setupRepsMinusButton;
        [SerializeField] private Button setupRepsPlusButton;
        [SerializeField] private TMP_Text setupSetsValueText;
        [SerializeField] private Button setupSetsMinusButton;
        [SerializeField] private Button setupSetsPlusButton;
        [SerializeField] private TMP_Text setupRestValueText;
        [SerializeField] private Button setupRestMinusButton;
        [SerializeField] private Button setupRestPlusButton;
        [SerializeField] private Button setupStartButton;
        [SerializeField] private Button setupBackButton;

        [Header("Circuit Step 1: Add Exercises One-by-One")]
        [SerializeField] private TMP_Text circuitStepTitleText;
        [SerializeField] private TMP_Text circuitAddedListText;
        [SerializeField] private CircuitExerciseChipBinding[] circuitExerciseChips;
        [SerializeField] private TMP_Text circuitStepRepsValueText;
        [SerializeField] private Button circuitStepRepsMinusButton;
        [SerializeField] private Button circuitStepRepsPlusButton;
        [SerializeField] private Button circuitNextExerciseButton;
        [SerializeField] private Button circuitFinishComposeButton;
        [SerializeField] private Button circuitStepBackButton;

        [Header("Circuit Step 2: Rounds & Rest Timers")]
        [SerializeField] private TMP_Text circuitConfigSummaryText;
        [SerializeField] private TMP_Text circuitRoundsValueText;
        [SerializeField] private Button circuitRoundsMinusButton;
        [SerializeField] private Button circuitRoundsPlusButton;
        [SerializeField] private TMP_Text circuitExRestValueText;
        [SerializeField] private Button circuitExRestMinusButton;
        [SerializeField] private Button circuitExRestPlusButton;
        [SerializeField] private TMP_Text circuitRoundRestValueText;
        [SerializeField] private Button circuitRoundRestMinusButton;
        [SerializeField] private Button circuitRoundRestPlusButton;
        [SerializeField] private Button openSaveCircuitModalButton;
        [SerializeField] private TMP_Text circuitSaveFeedbackText;
        [SerializeField] private Button circuitStartButton;
        [SerializeField] private Button circuitConfigBackButton;

        [Header("Save Circuit Name Modal")]
        [SerializeField] private GameObject saveCircuitModal;
        [SerializeField] private TMP_InputField saveCircuitNameInput;
        [SerializeField] private Button saveCircuitConfirmButton;
        [SerializeField] private Button saveCircuitCancelButton;

        [Header("Saved Circuits Panel Controls")]
        [SerializeField] private Transform savedCircuitsListContainer;
        [SerializeField] private GameObject savedCircuitCardTemplate;
        [SerializeField] private GameObject savedCircuitsEmptyState;
        [SerializeField] private Button savedCircuitsBackButton;

        [Header("Profile Panel Controls")]
        [SerializeField] private TMP_Text profileGenderText;
        [SerializeField] private TMP_Text profileGoalText;
        [SerializeField] private TMP_Text profileAreasText;
        [SerializeField] private TMP_Text profileLastPainText;
        [SerializeField] private Button profileEditButton;
        [SerializeField] private Button profileBackButton;

        [Header("Workout HUD Controls")]
        [SerializeField] private TMP_Text exerciseTitleText;
        [SerializeField] private TMP_Text timerText;
        [SerializeField] private Button helpButton;
        [SerializeField] private ExerciseGuideModal guideModal;
        [SerializeField] private Image repCounterCardBackground;
        [SerializeField] private TMP_Text setCounterText;
        [SerializeField] private TMP_Text repCountText;
        [SerializeField] private Image matchBarFill;
        [SerializeField] private TMP_Text matchPercentText;
        [SerializeField] private GameObject correctionBanner;
        [SerializeField] private Image correctionBannerBackground;
        [SerializeField] private TMP_Text correctionMessageText;
        [SerializeField] private Button endWorkoutButton;
        [SerializeField] private Button rotateAvatarButton;

        [Header("Workout Overlays (Ready / 5s Countdown / Rest)")]
        [SerializeField] private GameObject readyOverlay;
        [SerializeField] private Button startCountdownButton;
        [SerializeField] private TMP_Text readySummaryText;
        [SerializeField] private GameObject countdownOverlay;
        [SerializeField] private TMP_Text countdownNumberText;
        [SerializeField] private TMP_Text countdownLabelText;
        [SerializeField] private GameObject restOverlay;
        [SerializeField] private TMP_Text restTimerText;
        [SerializeField] private TMP_Text restNextSetText;
        [SerializeField] private Button skipRestButton;
        [SerializeField, Min(1)] private int startCountdownSeconds = 5;

        [Header("Summary Panel Controls (with VAS Pain Check-in)")]
        [SerializeField] private TMP_Text summaryExerciseText;
        [SerializeField] private TMP_Text summaryRepsText;
        [SerializeField] private TMP_Text summaryDurationText;
        [SerializeField] private TMP_Text summaryAvgMatchText;
        [SerializeField] private TMP_Text summaryErrorsText;
        [SerializeField] private Slider summaryPainSlider;
        [SerializeField] private TMP_Text summaryPainValueText;
        [SerializeField] private Button retryButton;
        [SerializeField] private Button backToMenuButton;
        [SerializeField] private Button summaryChooseExerciseButton;

        [Header("Results Panel Controls (Stats, Dropdown Filter & Date Groups)")]
        [SerializeField] private TMP_Text resultsTotalSessionsText;
        [SerializeField] private TMP_Text resultsTotalRepsText;
        [SerializeField] private TMP_Text resultsGlobalAvgMatchText;
        [SerializeField] private Button resultsAllFilterButton;
        [SerializeField] private Image resultsAllFilterBackground;
        [SerializeField] private TMP_Text resultsAllFilterLabel;
        [SerializeField] private TMP_Dropdown resultsExerciseDropdown;
        [SerializeField] private Transform resultsListContainer;
        [SerializeField] private GameObject resultDateHeaderTemplate;
        [SerializeField] private GameObject resultCardTemplate;
        [SerializeField] private GameObject resultsEmptyState;
        [SerializeField] private Button resultsBackButton;

        [Header("Settings Panel Controls")]
        [SerializeField] private Toggle showCorrectionBannerToggle;
        [SerializeField] private Toggle audioFeedbackToggle;
        [SerializeField] private Toggle showGhostAvatarToggle;
        [SerializeField] private Toggle showSkeletonToggle;
        [SerializeField] private Toggle useFrontCameraToggle;
        [SerializeField] private Slider ghostSpeedSlider;
        [SerializeField] private TMP_Text ghostSpeedValueText;
        [SerializeField] private Slider greenThresholdSlider;
        [SerializeField] private TMP_Text greenThresholdValueText;
        [SerializeField] private TMP_Text reminderFreqValueText;
        [SerializeField] private Button reminderFreqMinusButton;
        [SerializeField] private Button reminderFreqPlusButton;
        [SerializeField] private Button settingsBackButton;

        [Header("Match Bar Thresholds & Colors")]
        [SerializeField, Range(55f, 95f)] private float greenThreshold = 80f;
        [SerializeField, Range(0f, 100f)] private float yellowThreshold = 50f;
        [SerializeField] private Color greenColor = new Color(0.18f, 0.80f, 0.56f, 1f);
        [SerializeField] private Color yellowColor = new Color(0.96f, 0.76f, 0.14f, 1f);
        [SerializeField] private Color redColor = new Color(0.93f, 0.32f, 0.34f, 1f);
        [SerializeField] private Color activeChipColor = new Color(0.11f, 0.68f, 0.59f, 1f);
        [SerializeField] private Color inactiveChipColor = new Color(0.91f, 0.95f, 0.97f, 1f);
        [SerializeField] private Color darkTextColor = new Color(0.12f, 0.27f, 0.33f, 1f);
        [SerializeField, Min(0f)] private float barLerpSpeed = 10f;

        // Public Events
        public event Action<ExerciseType> OnExerciseSelected;
        public event Action<ExerciseType, int> OnExerciseSideChanged;
        public event Action<ExerciseType> OnWorkoutStarted;
        public event Action<int, int> OnSetStarted;
        public event Action OnRestStarted;
        public event Action OnWorkoutEnded;
        public event Action<bool> OnGhostAvatarSettingChanged;
        public event Action<bool> OnSkeletonVisibilitySettingChanged;
        public event Action<bool> OnUseFrontCameraSettingChanged;
        public event Action<float> OnGhostSpeedSettingChanged;
        public event Action<float> OnGreenThresholdSettingChanged;
        public event Action<bool> OnAudioFeedbackSettingChanged;
        public event Action<UserProfileData> OnUserProfileUpdated;
        public event Action OnRotateAvatarRequested;
        public event Action OnRepositionAvatarRequested;

        public UserProfileData UserProfile { get; private set; }
        public UIState CurrentState { get; private set; } = UIState.Home;
        public WorkoutPhase CurrentPhase { get; private set; } = WorkoutPhase.Ready;
        public ExerciseType CurrentExercise { get; private set; } = ExerciseType.AirSquat;
        public int ActiveSideIndex { get; private set; } = 0;
        public bool IsGuideModalOpen => _isPausedByGuide || (guideModal != null && guideModal.IsOpen);
        public bool IsWorkoutActive => CurrentState == UIState.Workout && CurrentPhase == WorkoutPhase.Active && !_isPausedByGuide;

        // Session configuration
        public int TargetRepsPerSet { get; private set; } = 10;
        public int TargetSets { get; private set; } = 3;
        public int RestDurationSeconds { get; private set; } = 30;
        public int CurrentSet { get; private set; } = 1;

        public bool ShowCorrectionBannerSetting { get; private set; } = true;
        public bool AudioFeedbackEnabled { get; private set; } = true;
        public bool ShowGhostAvatarEnabled { get; private set; } = true;
        public bool ShowSkeletonEnabled { get; private set; } = true;
        public bool UseFrontCameraEnabled { get; private set; } = true;
        public float GhostPlaybackSpeed { get; private set; } = 1.0f;
        public float GreenThresholdSetting => greenThreshold;

        private float _currentFillAmount = 1f;
        private float _targetFillAmount = 1f;
        private Color _targetBarColor;
        private float _sessionElapsed;
        private float _countdownRemaining;
        private float _restRemaining;
        private bool _isPausedByGuide;
        private bool _isSideSwitchCountdown;
        private const int SideSwitchCountdownSeconds = 5;

        // Session statistics
        private int _currentSetReps;
        private int _completedSetsReps;
        private int _completedSetsHoldSeconds;
        private int _completedSetsCount;
        private int _sampleCount;
        private double _matchPercentSum;
        private int _errorEventCount;
        private bool _wasInErrorState;
        private bool _painSliderTriggerBound;
        private WorkoutSessionRecord _lastSavedRecord;

        // Exercise selection state (requires explicit Confirm button press)
        private bool _hasSelectedExercise;
        private ExerciseType _selectedExerciseDraft = ExerciseType.AirSquat;

        // Circuit mode state (2-step builder + saved circuits + full rounds/exercises execution)
        private bool _isCircuitMode;
        private string _activeCircuitName = "Circuito";
        private readonly List<CircuitItem> _circuitItems = new List<CircuitItem>();
        private readonly List<SavedCircuitData> _savedCircuits = new List<SavedCircuitData>();
        private readonly List<GameObject> _spawnedSavedCircuitCards = new List<GameObject>();
        private ExerciseType _draftCircuitExercise = ExerciseType.AirSquat;
        private int _draftCircuitReps = 10;
        private int _circuitRounds = 3;
        private int _circuitRestBetweenExercises = 20;
        private int _circuitRestBetweenRounds = 60;
        private int _currentCircuitRound = 1;
        private int _currentCircuitExIndex = 0;

        // Results history & filter
        private string _activeResultsFilter = string.Empty;
        private readonly List<WorkoutSessionRecord> _sessionHistory = new List<WorkoutSessionRecord>();
        private readonly List<GameObject> _spawnedResultCards = new List<GameObject>();

        // Responsive Landscape Workout Mode (only active inside UIState.Workout)
        private CanvasScaler _rootCanvasScaler;
        private TMP_Text _orientationButtonLabel;
        private TMP_Text _readyHintText;
        private RectTransform _readyCardRt;
        private RectTransform _topBarRt;
        private RectTransform _repCardRt;
        private RectTransform _matchCardRt;
        private RectTransform _bannerRt;
        private RectTransform _orientBtnRt;
        private RectTransform _readyOverlayRt;
        private RectTransform _countdownOverlayRt;
        private RectTransform _restOverlayRt;
        private bool _isLandscapeWorkout;
        private bool _appliedLandscapeLayout;
        private GameObject _exitConfirmModal;
        private Button _exitCancelButton;
        private Button _exitConfirmButton;
        private float _lastBackHandledTime = -10f;
#if ENABLE_INPUT_SYSTEM
        private InputAction _backInputAction;
#endif

        // Workout TopBar flip-camera button & Enhanced Profile UI runtime refs
        private Button _workoutFlipCameraButton;
        private Sprite _flipCameraIconSprite;
        private Texture2D _flipCameraIconTex;
        private bool _profileEnhancedBuilt;
        private TMP_Text _profileBadgeText;
        private TMP_Text _profileTitleText;
        private TMP_Text _profileStatSessionsText;
        private TMP_Text _profileStatStreakText;
        private TMP_Text _profileStatMatchText;
        private TMP_Text _profileReminderHeaderText;
        private readonly Image[] _profileDayPillBgs = new Image[7];
        private readonly TMP_Text[] _profileDayPillLabels = new TMP_Text[7];
        private Button _profileExportButton;
        private TMP_Text _profileExportFeedbackText;

        public bool IsLandscapeWorkout => _isLandscapeWorkout;

        private void Awake()
        {
            Application.targetFrameRate = 60;
            SafeAreaFitter.ApplyModernSystemBars();
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            Screen.orientation = ScreenOrientation.Portrait;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            _targetBarColor = greenColor;
            if (animationFX == null)
                animationFX = GetComponent<UIAnimationFX>() ?? gameObject.AddComponent<UIAnimationFX>();

            CacheResponsiveWorkoutRefs();

            UserProfile = UserProfileStore.Load();
            LoadSettings();
            LoadSessionHistory();
            LoadSavedCircuits();
            EnsureAffondiUIButtons();
            EnsureExtraSummaryAndExitUI();
            ApplySettingsScreenCleanup();
            EnsureWorkoutFlipCameraButton();
            ApplySafeAreaToAllPanels();
            SetupAndroidBackInputAction();
            BindControls();
        }

        private void OnEnable()
        {
#if ENABLE_INPUT_SYSTEM
            _backInputAction?.Enable();
#endif
        }

        private void OnDisable()
        {
#if ENABLE_INPUT_SYSTEM
            _backInputAction?.Disable();
#endif
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (hasFocus)
            {
                SafeAreaFitter.ApplyModernSystemBars();
                Screen.sleepTimeout = SleepTimeout.NeverSleep;
            }
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            if (!pauseStatus)
                Screen.sleepTimeout = SleepTimeout.NeverSleep;
        }

        private void OnApplicationQuit()
        {
            Screen.sleepTimeout = SleepTimeout.SystemSetting;
        }

        /// <summary>
        /// Ensures newly added exercises (Affondi, ChildPose, GluteBridge, KneesToChest) are available
        /// in the single-exercise list, circuit chips, and results dropdown even if the scene has not been rebuilt with BuildTestUI yet.
        /// </summary>
        private void EnsureAffondiUIButtons()
        {
            ExerciseType[] dynamicExercises =
            {
                ExerciseType.Affondi,
                ExerciseType.ChildPose,
                ExerciseType.GluteBridge,
                ExerciseType.KneesToChest
            };

            for (int e = 0; e < dynamicExercises.Length; e++)
            {
                EnsureSingleExerciseUIBindings(dynamicExercises[e]);
            }

            FixCircuitStepChipsLayout();
        }

        /// <summary>
        /// Refits the "Crea Circuito" exercise chips grid into a clean masked ScrollRect sized for 10+ exercises
        /// and shifts the reps stepper row down so chips never overlap the "- 10 +" controls on mobile screens.
        /// </summary>
        private void FixCircuitStepChipsLayout()
        {
            if (circuitStepPanel == null)
                return;

            Transform cardTr = circuitStepPanel.transform.Find("CircuitStepCard")
                            ?? circuitStepPanel.transform.Find("SafeAreaContainer/CircuitStepCard");
            if (cardTr == null)
                return;

            Transform gridTr = cardTr.Find("CircuitChipsGrid");
            if (gridTr != null && cardTr.Find("CircuitChipsScrollView") == null)
            {
                RectTransform gridRt = gridTr.GetComponent<RectTransform>();
                GridLayoutGroup gl = gridTr.GetComponent<GridLayoutGroup>();

                // Create masked ScrollView container occupying y = [-198 .. -654] (height 456px)
                GameObject scrollGo = new GameObject("CircuitChipsScrollView", typeof(RectTransform), typeof(ScrollRect));
                scrollGo.transform.SetParent(cardTr, false);
                scrollGo.transform.SetSiblingIndex(gridTr.GetSiblingIndex());

                RectTransform scrollRt = scrollGo.GetComponent<RectTransform>();
                scrollRt.anchorMin = new Vector2(0.5f, 1f);
                scrollRt.anchorMax = new Vector2(0.5f, 1f);
                scrollRt.pivot = new Vector2(0.5f, 1f);
                scrollRt.anchoredPosition = new Vector2(0f, -198f);
                scrollRt.sizeDelta = new Vector2(840f, 456f);

                ScrollRect sr = scrollGo.GetComponent<ScrollRect>();
                sr.horizontal = false;
                sr.vertical = true;
                sr.movementType = ScrollRect.MovementType.Elastic;
                sr.scrollSensitivity = 35f;

                GameObject viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
                viewportGo.transform.SetParent(scrollGo.transform, false);
                RectTransform vpRt = viewportGo.GetComponent<RectTransform>();
                vpRt.anchorMin = Vector2.zero;
                vpRt.anchorMax = Vector2.one;
                vpRt.offsetMin = Vector2.zero;
                vpRt.offsetMax = Vector2.zero;
                sr.viewport = vpRt;

                // Reparent the existing grid inside Viewport as scrollable Content
                gridTr.SetParent(viewportGo.transform, false);
                if (gridRt != null)
                {
                    gridRt.anchorMin = new Vector2(0f, 1f);
                    gridRt.anchorMax = new Vector2(1f, 1f);
                    gridRt.pivot = new Vector2(0.5f, 1f);
                    gridRt.anchoredPosition = Vector2.zero;
                    gridRt.sizeDelta = Vector2.zero;
                }

                if (gl != null)
                {
                    gl.cellSize = new Vector2(395f, 76f);
                    gl.spacing = new Vector2(24f, 14f);
                    gl.padding = new RectOffset(0, 0, 4, 8);
                    gl.childAlignment = TextAnchor.UpperCenter;
                }

                ContentSizeFitter csf = gridTr.GetComponent<ContentSizeFitter>() ?? gridTr.gameObject.AddComponent<ContentSizeFitter>();
                csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

                sr.content = gridRt;
            }

            // Shift the Reps stepper cleanly below the 10-chip area (into the whitespace above the action buttons)
            Transform stepperTr = cardTr.Find("StepRepsHolder");
            if (stepperTr != null)
            {
                RectTransform stepRt = stepperTr.GetComponent<RectTransform>();
                if (stepRt != null)
                {
                    stepRt.anchoredPosition = new Vector2(0f, -682f);
                }
            }
        }

        private void EnsureSingleExerciseUIBindings(ExerciseType targetExercise)
        {
            string displayName = GetExerciseDisplayName(targetExercise);

            if (exerciseButtons != null && exerciseButtons.Length > 0)
            {
                bool exists = false;
                for (int i = 0; i < exerciseButtons.Length; i++)
                {
                    if (exerciseButtons[i].exercise == targetExercise)
                    {
                        exists = true;
                        break;
                    }
                }

                if (!exists)
                {
                    ExerciseButtonBinding template = exerciseButtons[exerciseButtons.Length - 1];
                    if (template.button != null)
                    {
                        GameObject cloneGo = Instantiate(template.button.gameObject, template.button.transform.parent);
                        cloneGo.name = $"Btn_{targetExercise}";
                        Button cloneBtn = cloneGo.GetComponent<Button>();
                        Image cloneBg = cloneGo.GetComponent<Image>();
                        TMP_Text cloneLabel = cloneGo.GetComponentInChildren<TMP_Text>(true);
                        if (cloneLabel != null)
                            cloneLabel.text = displayName;

                        Transform starTr = cloneGo.transform.Find("RecommendedStar");
                        GameObject cloneStar = starTr != null ? starTr.gameObject : null;
                        if (cloneStar != null)
                            cloneStar.SetActive(false);

                        Array.Resize(ref exerciseButtons, exerciseButtons.Length + 1);
                        exerciseButtons[exerciseButtons.Length - 1] = new ExerciseButtonBinding
                        {
                            exercise = targetExercise,
                            button = cloneBtn,
                            background = cloneBg,
                            recommendedStarIcon = cloneStar
                        };
                    }
                }
            }

            if (circuitExerciseChips != null && circuitExerciseChips.Length > 0)
            {
                bool hasChip = false;
                for (int i = 0; i < circuitExerciseChips.Length; i++)
                {
                    if (circuitExerciseChips[i].exercise == targetExercise)
                    {
                        hasChip = true;
                        break;
                    }
                }

                if (!hasChip)
                {
                    CircuitExerciseChipBinding template = circuitExerciseChips[circuitExerciseChips.Length - 1];
                    if (template.button != null)
                    {
                        GameObject cloneGo = Instantiate(template.button.gameObject, template.button.transform.parent);
                        cloneGo.name = $"Chip_{targetExercise}";
                        Button cloneBtn = cloneGo.GetComponent<Button>();
                        Image cloneBg = cloneGo.GetComponent<Image>();
                        TMP_Text cloneLabel = cloneGo.GetComponentInChildren<TMP_Text>(true);
                        if (cloneLabel != null)
                            cloneLabel.text = displayName;

                        Array.Resize(ref circuitExerciseChips, circuitExerciseChips.Length + 1);
                        circuitExerciseChips[circuitExerciseChips.Length - 1] = new CircuitExerciseChipBinding
                        {
                            exercise = targetExercise,
                            button = cloneBtn,
                            background = cloneBg,
                            label = cloneLabel
                        };
                    }
                }
            }

            if (resultsExerciseDropdown != null && resultsExerciseDropdown.options != null)
            {
                bool hasOption = false;
                for (int i = 0; i < resultsExerciseDropdown.options.Count; i++)
                {
                    if (string.Equals(resultsExerciseDropdown.options[i].text, displayName, StringComparison.OrdinalIgnoreCase))
                    {
                        hasOption = true;
                        break;
                    }
                }

                if (!hasOption)
                {
                    int insertIdx = Mathf.Max(0, resultsExerciseDropdown.options.Count - 1);
                    resultsExerciseDropdown.options.Insert(insertIdx, new TMP_Dropdown.OptionData(displayName));
                }
            }
        }

        private void SetupAndroidBackInputAction()
        {
#if ENABLE_INPUT_SYSTEM
            if (_backInputAction != null)
                return;

            _backInputAction = new InputAction("AndroidBack", InputActionType.Button);
            _backInputAction.AddBinding("<Keyboard>/escape");
            _backInputAction.AddBinding("*/{Back}");
            _backInputAction.AddBinding("*/{Cancel}");
            _backInputAction.performed += OnBackInputPerformed;
            _backInputAction.Enable();
#endif
        }

#if ENABLE_INPUT_SYSTEM
        private void OnBackInputPerformed(InputAction.CallbackContext _)
        {
            TryHandleBackButtonPressed();
        }
#endif

        private static bool WasBackButtonPressedThisFrame()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
                return true;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.Escape))
                return true;
#endif
            return false;
        }

        private void TryHandleBackButtonPressed()
        {
            // Debounce so InputAction.performed + Update() polling never double-fire on the same press
            if (Time.unscaledTime - _lastBackHandledTime < 0.2f)
                return;

            _lastBackHandledTime = Time.unscaledTime;
            HandleBackButtonPressed();
        }

        private void HandleBackButtonPressed()
        {
            if (_exitConfirmModal != null && _exitConfirmModal.activeSelf)
            {
                HideExitConfirmModal();
                return;
            }

            if (saveCircuitModal != null && saveCircuitModal.activeSelf)
            {
                CloseSaveCircuitModal();
                return;
            }

            if (guideModal != null && guideModal.IsOpen)
            {
                guideModal.Close();
                return;
            }

            if (onboardingManager != null && onboardingManager.gameObject.activeInHierarchy)
            {
                if (!onboardingManager.TryGoBack())
                    ShowExitConfirmModal();
                return;
            }

            switch (CurrentState)
            {
                case UIState.Home:
                case UIState.Workout:
                    ShowExitConfirmModal();
                    break;
                case UIState.ExerciseSelect:
                case UIState.Profile:
                case UIState.Results:
                case UIState.Settings:
                case UIState.Summary:
                    ShowHome();
                    break;
                case UIState.ExerciseSetup:
                case UIState.SavedCircuits:
                case UIState.CircuitStep:
                    ShowExerciseSelect();
                    break;
                case UIState.CircuitConfig:
                    ReturnToCircuitComposition();
                    break;
            }
        }

        private void ApplySafeAreaToAllPanels()
        {
            AttachSafeCardFit(SafeAreaFitter.WrapPanelChildren(homePanel), "HomeCard", headerReservedHeight: 40f);
            SafeAreaFitter.WrapPanelChildren(exerciseSelectPanel);
            AttachSafeCardFit(SafeAreaFitter.WrapPanelChildren(exerciseSetupPanel), "SetupCard", headerReservedHeight: 210f);
            AttachSafeCardFit(SafeAreaFitter.WrapPanelChildren(circuitStepPanel), "CircuitStepCard", headerReservedHeight: 210f);
            AttachSafeCardFit(SafeAreaFitter.WrapPanelChildren(circuitConfigPanel), "CircuitConfigCard", headerReservedHeight: 210f);
            SafeAreaFitter.WrapPanelChildren(savedCircuitsPanel);
            AttachSafeCardFit(SafeAreaFitter.WrapPanelChildren(profilePanel), "ProfileCard", headerReservedHeight: 210f);
            SafeAreaFitter.WrapPanelChildren(resultsPanel);
            SafeAreaFitter.WrapPanelChildren(settingsPanel);
            SafeAreaFitter.WrapPanelChildren(workoutPanel);
            AttachSafeCardFit(SafeAreaFitter.WrapPanelChildren(summaryPanel), "SummaryCard", headerReservedHeight: 40f);
            if (onboardingManager != null)
                SafeAreaFitter.WrapPanelChildren(onboardingManager.gameObject);
            EnsureOrientationButtonClickable();
        }

        private static void AttachSafeCardFit(RectTransform safeContainer, string cardName, float headerReservedHeight)
        {
            if (safeContainer == null || string.IsNullOrEmpty(cardName))
                return;

            Transform cardTr = safeContainer.Find(cardName);
            if (cardTr == null)
                return;

            SafeAreaCardFitter cardFitter = cardTr.GetComponent<SafeAreaCardFitter>() ?? cardTr.gameObject.AddComponent<SafeAreaCardFitter>();
            cardFitter.Configure(safeContainer, headerReservedHeight);
        }

        private void ShowExitConfirmModal()
        {
            if (_exitConfirmModal == null)
                return;

            _exitConfirmModal.transform.SetAsLastSibling();
            _exitConfirmModal.SetActive(true);
        }

        private void HideExitConfirmModal()
        {
            if (_exitConfirmModal != null)
                _exitConfirmModal.SetActive(false);
        }

        private void QuitApplication()
        {
            Screen.sleepTimeout = SleepTimeout.SystemSetting;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void EnsureExtraSummaryAndExitUI()
        {
            // 1. Add "Scegli altro esercizio" button on Summary panel above Retry / Home row
            if (summaryChooseExerciseButton == null && retryButton != null)
            {
                Transform buttonsRow = retryButton.transform.parent;
                Transform summaryCard = buttonsRow != null ? buttonsRow.parent : (summaryPanel != null ? summaryPanel.transform : null);
                if (summaryCard != null)
                {
                    GameObject chooseGo = Instantiate(retryButton.gameObject, summaryCard);
                    chooseGo.name = "ChooseOtherExerciseButton";

                    LayoutElement le = chooseGo.GetComponent<LayoutElement>();
                    if (le != null)
                        Destroy(le);

                    RectTransform rt = chooseGo.GetComponent<RectTransform>();
                    rt.anchorMin = new Vector2(0.5f, 0f);
                    rt.anchorMax = new Vector2(0.5f, 0f);
                    rt.pivot = new Vector2(0.5f, 0f);
                    rt.anchoredPosition = new Vector2(0f, 214f);
                    rt.sizeDelta = new Vector2(780f, 112f);

                    UIGradient grad = chooseGo.GetComponent<UIGradient>();
                    if (grad != null)
                    {
                        grad.SetColors(new Color(0.32f, 0.78f, 0.94f, 1f), new Color(0.14f, 0.58f, 0.85f, 1f));
                    }
                    else
                    {
                        Image img = chooseGo.GetComponent<Image>();
                        if (img != null)
                            img.color = new Color(0.18f, 0.65f, 0.87f, 1f);
                    }

                    TMP_Text lbl = chooseGo.GetComponentInChildren<TMP_Text>(true);
                    if (lbl != null)
                    {
                        lbl.text = "Scegli altro esercizio";
                        lbl.color = Color.white;
                        lbl.fontSize = 36f;
                    }

                    summaryChooseExerciseButton = chooseGo.GetComponent<Button>();
                }
            }

            // 2. Build Home Back-button Exit Confirmation Modal
            if (_exitConfirmModal == null)
            {
                Transform canvasRoot = homePanel != null && homePanel.transform.parent != null
                    ? homePanel.transform.parent
                    : transform;

                _exitConfirmModal = new GameObject("ExitConfirmModal", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                _exitConfirmModal.transform.SetParent(canvasRoot, false);
                RectTransform modalRt = _exitConfirmModal.GetComponent<RectTransform>();
                modalRt.anchorMin = Vector2.zero;
                modalRt.anchorMax = Vector2.one;
                modalRt.offsetMin = Vector2.zero;
                modalRt.offsetMax = Vector2.zero;

                Image scrim = _exitConfirmModal.GetComponent<Image>();
                scrim.color = new Color(0.03f, 0.09f, 0.12f, 0.58f);
                scrim.raycastTarget = true;

                // Card container
                GameObject cardGo = new GameObject("ExitCard", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                cardGo.transform.SetParent(_exitConfirmModal.transform, false);
                RectTransform cardRt = cardGo.GetComponent<RectTransform>();
                cardRt.anchorMin = new Vector2(0.5f, 0.5f);
                cardRt.anchorMax = new Vector2(0.5f, 0.5f);
                cardRt.pivot = new Vector2(0.5f, 0.5f);
                cardRt.anchoredPosition = Vector2.zero;
                cardRt.sizeDelta = new Vector2(820f, 440f);

                Image cardImg = cardGo.GetComponent<Image>();
                cardImg.color = Color.white;
                if (summaryPanel != null)
                {
                    Transform sc = summaryPanel.transform.Find("SummaryCard");
                    Image refCardImg = sc != null ? sc.GetComponent<Image>() : null;
                    if (refCardImg != null && refCardImg.sprite != null)
                    {
                        cardImg.sprite = refCardImg.sprite;
                        cardImg.type = refCardImg.type;
                    }
                }

                TMP_FontAsset sharedFont = null;
                if (exerciseTitleText != null) sharedFont = exerciseTitleText.font;
                else if (homeWeeklyGoalText != null) sharedFont = homeWeeklyGoalText.font;
                else if (summaryExerciseText != null) sharedFont = summaryExerciseText.font;

                // Title
                GameObject titleGo = new GameObject("Title", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                titleGo.transform.SetParent(cardGo.transform, false);
                RectTransform titleRt = titleGo.GetComponent<RectTransform>();
                titleRt.anchorMin = new Vector2(0.5f, 1f);
                titleRt.anchorMax = new Vector2(0.5f, 1f);
                titleRt.pivot = new Vector2(0.5f, 1f);
                titleRt.anchoredPosition = new Vector2(0f, -52f);
                titleRt.sizeDelta = new Vector2(720f, 64f);

                TMP_Text titleTxt = titleGo.GetComponent<TMP_Text>();
                if (sharedFont != null) titleTxt.font = sharedFont;
                titleTxt.text = "Uscire dall'app?";
                titleTxt.fontSize = 46f;
                titleTxt.fontStyle = FontStyles.Bold;
                titleTxt.color = darkTextColor;
                titleTxt.alignment = TextAlignmentOptions.Center;

                // Message
                GameObject msgGo = new GameObject("Message", typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
                msgGo.transform.SetParent(cardGo.transform, false);
                RectTransform msgRt = msgGo.GetComponent<RectTransform>();
                msgRt.anchorMin = new Vector2(0.5f, 1f);
                msgRt.anchorMax = new Vector2(0.5f, 1f);
                msgRt.pivot = new Vector2(0.5f, 1f);
                msgRt.anchoredPosition = new Vector2(0f, -134f);
                msgRt.sizeDelta = new Vector2(720f, 96f);

                TMP_Text msgTxt = msgGo.GetComponent<TMP_Text>();
                if (sharedFont != null) msgTxt.font = sharedFont;
                msgTxt.text = "Sei sicuro di voler chiudere Rehab TrA.I.ner?";
                msgTxt.fontSize = 32f;
                msgTxt.color = new Color(0.32f, 0.44f, 0.49f, 1f);
                msgTxt.alignment = TextAlignmentOptions.Center;
                msgTxt.textWrappingMode = TextWrappingModes.Normal;

                // Buttons row
                GameObject rowGo = new GameObject("ButtonsRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                rowGo.transform.SetParent(cardGo.transform, false);
                RectTransform rowRt = rowGo.GetComponent<RectTransform>();
                rowRt.anchorMin = new Vector2(0.5f, 0f);
                rowRt.anchorMax = new Vector2(0.5f, 0f);
                rowRt.pivot = new Vector2(0.5f, 0f);
                rowRt.anchoredPosition = new Vector2(0f, 52f);
                rowRt.sizeDelta = new Vector2(720f, 114f);

                HorizontalLayoutGroup hlg = rowGo.GetComponent<HorizontalLayoutGroup>();
                hlg.spacing = 28f;
                hlg.childAlignment = TextAnchor.MiddleCenter;
                hlg.childControlWidth = true;
                hlg.childControlHeight = true;
                hlg.childForceExpandWidth = true;
                hlg.childForceExpandHeight = true;

                Button cancelTemplate = backToMenuButton != null ? backToMenuButton : retryButton;
                Button confirmTemplate = retryButton != null ? retryButton : backToMenuButton;

                if (cancelTemplate != null)
                {
                    GameObject cancelGo = Instantiate(cancelTemplate.gameObject, rowGo.transform);
                    cancelGo.name = "Btn_CancelExit";
                    TMP_Text cLbl = cancelGo.GetComponentInChildren<TMP_Text>(true);
                    if (cLbl != null)
                    {
                        cLbl.text = "Annulla";
                        cLbl.color = darkTextColor;
                        cLbl.fontSize = 36f;
                    }
                    _exitCancelButton = cancelGo.GetComponent<Button>();
                }

                if (confirmTemplate != null)
                {
                    GameObject confirmGo = Instantiate(confirmTemplate.gameObject, rowGo.transform);
                    confirmGo.name = "Btn_ConfirmExit";
                    UIGradient grad = confirmGo.GetComponent<UIGradient>();
                    if (grad != null)
                    {
                        grad.SetColors(new Color(0.98f, 0.44f, 0.44f, 1f), new Color(0.86f, 0.22f, 0.30f, 1f));
                    }
                    else
                    {
                        Image img = confirmGo.GetComponent<Image>();
                        if (img != null) img.color = redColor;
                    }
                    TMP_Text qLbl = confirmGo.GetComponentInChildren<TMP_Text>(true);
                    if (qLbl != null)
                    {
                        qLbl.text = "Esci";
                        qLbl.color = Color.white;
                        qLbl.fontSize = 36f;
                    }
                    _exitConfirmButton = confirmGo.GetComponent<Button>();
                }

                _exitConfirmModal.SetActive(false);
            }
        }

        private void Start()
        {
            if (guideModal != null)
                guideModal.Close();

            if (onboardingManager != null && !UserProfile.onboardingCompleted)
            {
                HideAllMainPanels();
                onboardingManager.BeginOnboarding(UserProfile, isEditingProfile: false);
            }
            else
            {
                if (onboardingManager != null)
                    onboardingManager.Hide();

                WorkoutNotificationScheduler.SyncSchedule(UserProfile);
                ShowHome();
            }
        }

        private void Update()
        {
            if (WasBackButtonPressedThisFrame())
            {
                TryHandleBackButtonPressed();
            }

            bool shouldUseLandscapeLayout = (CurrentState == UIState.Workout) && (_isLandscapeWorkout || Screen.width > Screen.height);
            if (shouldUseLandscapeLayout != _appliedLandscapeLayout)
            {
                ApplyResponsiveWorkoutLayout(shouldUseLandscapeLayout);
            }

            if (CurrentState != UIState.Workout || _isPausedByGuide)
                return;

            float dt = Time.deltaTime;
            switch (CurrentPhase)
            {
                case WorkoutPhase.Countdown:
                    UpdateCountdown(dt);
                    break;
                case WorkoutPhase.Active:
                    _sessionElapsed += dt;
                    UpdateTimerLabel(_sessionElapsed);
                    UpdateMatchBarVisual(dt);
                    break;
                case WorkoutPhase.Rest:
                    UpdateRestTimer(dt);
                    break;
            }
        }

        private void OnDestroy()
        {
#if ENABLE_INPUT_SYSTEM
            if (_backInputAction != null)
            {
                _backInputAction.performed -= OnBackInputPerformed;
                _backInputAction.Disable();
                _backInputAction.Dispose();
                _backInputAction = null;
            }
#endif
            Screen.sleepTimeout = SleepTimeout.SystemSetting;
            if (_flipCameraIconSprite != null)
            {
                Destroy(_flipCameraIconSprite);
                _flipCameraIconSprite = null;
            }
            if (_flipCameraIconTex != null)
            {
                Destroy(_flipCameraIconTex);
                _flipCameraIconTex = null;
            }
            UnbindControls();
        }

        #region Binding

        private void BindControls()
        {
            if (homeChooseExerciseButton != null) homeChooseExerciseButton.onClick.AddListener(ShowExerciseSelect);
            if (homeResultsButton != null) homeResultsButton.onClick.AddListener(ShowResults);
            if (homeProfileButton != null) homeProfileButton.onClick.AddListener(ShowProfile);
            if (homeSettingsButton != null) homeSettingsButton.onClick.AddListener(ShowSettings);

            if (exerciseSelectBackButton != null) exerciseSelectBackButton.onClick.AddListener(ShowHome);
            if (openCircuitSetupButton != null) openCircuitSetupButton.onClick.AddListener(ShowCircuitSetup);
            if (openSavedCircuitsButton != null) openSavedCircuitsButton.onClick.AddListener(ShowSavedCircuits);
            if (exerciseConfirmButton != null) exerciseConfirmButton.onClick.AddListener(ConfirmSelectedExercise);

            if (exerciseButtons != null)
            {
                for (int i = 0; i < exerciseButtons.Length; i++)
                {
                    ExerciseType exercise = exerciseButtons[i].exercise;
                    if (exerciseButtons[i].button != null)
                        exerciseButtons[i].button.onClick.AddListener(() => SelectExerciseInList(exercise));
                }
            }

            // Setup controls
            if (setupRepsMinusButton != null) setupRepsMinusButton.onClick.AddListener(() => AdjustReps(-1));
            if (setupRepsPlusButton != null) setupRepsPlusButton.onClick.AddListener(() => AdjustReps(1));
            if (setupSetsMinusButton != null) setupSetsMinusButton.onClick.AddListener(() => AdjustSets(-1));
            if (setupSetsPlusButton != null) setupSetsPlusButton.onClick.AddListener(() => AdjustSets(1));
            if (setupRestMinusButton != null) setupRestMinusButton.onClick.AddListener(() => AdjustRest(-5));
            if (setupRestPlusButton != null) setupRestPlusButton.onClick.AddListener(() => AdjustRest(5));
            if (setupStartButton != null) setupStartButton.onClick.AddListener(() => StartWorkout(CurrentExercise));
            if (setupBackButton != null) setupBackButton.onClick.AddListener(ShowExerciseSelect);

            // Circuit Step 1 controls
            if (circuitExerciseChips != null)
            {
                for (int i = 0; i < circuitExerciseChips.Length; i++)
                {
                    ExerciseType ex = circuitExerciseChips[i].exercise;
                    if (circuitExerciseChips[i].button != null)
                        circuitExerciseChips[i].button.onClick.AddListener(() => SelectDraftCircuitExercise(ex));
                }
            }
            if (circuitStepRepsMinusButton != null) circuitStepRepsMinusButton.onClick.AddListener(() => AdjustDraftCircuitReps(-1));
            if (circuitStepRepsPlusButton != null) circuitStepRepsPlusButton.onClick.AddListener(() => AdjustDraftCircuitReps(1));
            if (circuitNextExerciseButton != null) circuitNextExerciseButton.onClick.AddListener(CommitDraftAndNextCircuitExercise);
            if (circuitFinishComposeButton != null) circuitFinishComposeButton.onClick.AddListener(FinishCircuitComposition);
            if (circuitStepBackButton != null) circuitStepBackButton.onClick.AddListener(GoBackInCircuitStep);

            // Circuit Step 2 controls
            if (circuitRoundsMinusButton != null) circuitRoundsMinusButton.onClick.AddListener(() => AdjustCircuitRounds(-1));
            if (circuitRoundsPlusButton != null) circuitRoundsPlusButton.onClick.AddListener(() => AdjustCircuitRounds(1));
            if (circuitExRestMinusButton != null) circuitExRestMinusButton.onClick.AddListener(() => AdjustCircuitExRest(-5));
            if (circuitExRestPlusButton != null) circuitExRestPlusButton.onClick.AddListener(() => AdjustCircuitExRest(5));
            if (circuitRoundRestMinusButton != null) circuitRoundRestMinusButton.onClick.AddListener(() => AdjustCircuitRoundRest(-5));
            if (circuitRoundRestPlusButton != null) circuitRoundRestPlusButton.onClick.AddListener(() => AdjustCircuitRoundRest(5));
            if (openSaveCircuitModalButton != null) openSaveCircuitModalButton.onClick.AddListener(OpenSaveCircuitModal);
            if (saveCircuitConfirmButton != null) saveCircuitConfirmButton.onClick.AddListener(ConfirmSaveCircuit);
            if (saveCircuitCancelButton != null) saveCircuitCancelButton.onClick.AddListener(CloseSaveCircuitModal);
            if (circuitStartButton != null) circuitStartButton.onClick.AddListener(StartCircuitWorkout);
            if (circuitConfigBackButton != null) circuitConfigBackButton.onClick.AddListener(ReturnToCircuitComposition);
            if (savedCircuitsBackButton != null) savedCircuitsBackButton.onClick.AddListener(ShowExerciseSelect);

            // Profile controls
            if (profileEditButton != null) profileEditButton.onClick.AddListener(ReopenOnboarding);
            if (profileBackButton != null) profileBackButton.onClick.AddListener(ShowHome);

            // Workout HUD & overlays
            if (helpButton != null) helpButton.onClick.AddListener(OpenExerciseGuide);
            if (_workoutFlipCameraButton != null) _workoutFlipCameraButton.onClick.AddListener(ToggleWorkoutCameraFacing);
            if (guideModal != null) guideModal.OnClosed += HandleGuideClosed;
            if (startCountdownButton != null) startCountdownButton.onClick.AddListener(BeginStartCountdown);
            if (skipRestButton != null) skipRestButton.onClick.AddListener(SkipRest);
            if (endWorkoutButton != null) endWorkoutButton.onClick.AddListener(EndWorkout);
            if (rotateAvatarButton != null) rotateAvatarButton.onClick.AddListener(ToggleWorkoutOrientation);

            // Summary controls
            if (summaryPainSlider != null)
            {
                summaryPainSlider.onValueChanged.AddListener(HandlePainSliderChanged);
                BindPainSliderPointerTrigger();
            }
            if (retryButton != null) retryButton.onClick.AddListener(RetryLastWorkout);
            if (backToMenuButton != null) backToMenuButton.onClick.AddListener(ShowHome);
            if (summaryChooseExerciseButton != null) summaryChooseExerciseButton.onClick.AddListener(ShowExerciseSelect);
            if (_exitCancelButton != null) _exitCancelButton.onClick.AddListener(HideExitConfirmModal);
            if (_exitConfirmButton != null) _exitConfirmButton.onClick.AddListener(QuitApplication);

            // Results controls
            if (resultsBackButton != null) resultsBackButton.onClick.AddListener(ShowHome);
            if (resultsAllFilterButton != null) resultsAllFilterButton.onClick.AddListener(SelectAllResultsFilter);
            if (resultsExerciseDropdown != null) resultsExerciseDropdown.onValueChanged.AddListener(HandleResultsDropdownChanged);

            // Settings & Onboarding
            if (settingsBackButton != null) settingsBackButton.onClick.AddListener(ShowHome);
            if (showCorrectionBannerToggle != null) showCorrectionBannerToggle.onValueChanged.AddListener(HandleCorrectionBannerToggle);
            if (audioFeedbackToggle != null) audioFeedbackToggle.onValueChanged.AddListener(HandleAudioFeedbackToggle);
            if (showGhostAvatarToggle != null) showGhostAvatarToggle.onValueChanged.AddListener(HandleGhostAvatarToggle);
            if (showSkeletonToggle != null) showSkeletonToggle.onValueChanged.AddListener(HandleSkeletonToggle);
            if (useFrontCameraToggle != null) useFrontCameraToggle.onValueChanged.AddListener(HandleFrontCameraToggle);
            if (ghostSpeedSlider != null) ghostSpeedSlider.onValueChanged.AddListener(HandleGhostSpeedSlider);
            if (greenThresholdSlider != null) greenThresholdSlider.onValueChanged.AddListener(HandleGreenThresholdSlider);
            if (reminderFreqMinusButton != null) reminderFreqMinusButton.onClick.AddListener(() => AdjustReminderFrequency(-1));
            if (reminderFreqPlusButton != null) reminderFreqPlusButton.onClick.AddListener(() => AdjustReminderFrequency(1));
            if (onboardingManager != null) onboardingManager.OnOnboardingCompleted += HandleOnboardingCompleted;
        }

        private void UnbindControls()
        {
            if (homeChooseExerciseButton != null) homeChooseExerciseButton.onClick.RemoveAllListeners();
            if (homeResultsButton != null) homeResultsButton.onClick.RemoveAllListeners();
            if (homeProfileButton != null) homeProfileButton.onClick.RemoveAllListeners();
            if (homeSettingsButton != null) homeSettingsButton.onClick.RemoveAllListeners();
            if (exerciseSelectBackButton != null) exerciseSelectBackButton.onClick.RemoveAllListeners();
            if (openCircuitSetupButton != null) openCircuitSetupButton.onClick.RemoveAllListeners();
            if (openSavedCircuitsButton != null) openSavedCircuitsButton.onClick.RemoveAllListeners();
            if (exerciseConfirmButton != null) exerciseConfirmButton.onClick.RemoveAllListeners();

            if (exerciseButtons != null)
                for (int i = 0; i < exerciseButtons.Length; i++)
                    if (exerciseButtons[i].button != null) exerciseButtons[i].button.onClick.RemoveAllListeners();

            if (setupRepsMinusButton != null) setupRepsMinusButton.onClick.RemoveAllListeners();
            if (setupRepsPlusButton != null) setupRepsPlusButton.onClick.RemoveAllListeners();
            if (setupSetsMinusButton != null) setupSetsMinusButton.onClick.RemoveAllListeners();
            if (setupSetsPlusButton != null) setupSetsPlusButton.onClick.RemoveAllListeners();
            if (setupRestMinusButton != null) setupRestMinusButton.onClick.RemoveAllListeners();
            if (setupRestPlusButton != null) setupRestPlusButton.onClick.RemoveAllListeners();
            if (setupStartButton != null) setupStartButton.onClick.RemoveAllListeners();
            if (setupBackButton != null) setupBackButton.onClick.RemoveAllListeners();

            if (circuitExerciseChips != null)
                for (int i = 0; i < circuitExerciseChips.Length; i++)
                    if (circuitExerciseChips[i].button != null) circuitExerciseChips[i].button.onClick.RemoveAllListeners();

            if (circuitStepRepsMinusButton != null) circuitStepRepsMinusButton.onClick.RemoveAllListeners();
            if (circuitStepRepsPlusButton != null) circuitStepRepsPlusButton.onClick.RemoveAllListeners();
            if (circuitNextExerciseButton != null) circuitNextExerciseButton.onClick.RemoveAllListeners();
            if (circuitFinishComposeButton != null) circuitFinishComposeButton.onClick.RemoveAllListeners();
            if (circuitStepBackButton != null) circuitStepBackButton.onClick.RemoveAllListeners();

            if (circuitRoundsMinusButton != null) circuitRoundsMinusButton.onClick.RemoveAllListeners();
            if (circuitRoundsPlusButton != null) circuitRoundsPlusButton.onClick.RemoveAllListeners();
            if (circuitExRestMinusButton != null) circuitExRestMinusButton.onClick.RemoveAllListeners();
            if (circuitExRestPlusButton != null) circuitExRestPlusButton.onClick.RemoveAllListeners();
            if (circuitRoundRestMinusButton != null) circuitRoundRestMinusButton.onClick.RemoveAllListeners();
            if (circuitRoundRestPlusButton != null) circuitRoundRestPlusButton.onClick.RemoveAllListeners();
            if (openSaveCircuitModalButton != null) openSaveCircuitModalButton.onClick.RemoveAllListeners();
            if (saveCircuitConfirmButton != null) saveCircuitConfirmButton.onClick.RemoveAllListeners();
            if (saveCircuitCancelButton != null) saveCircuitCancelButton.onClick.RemoveAllListeners();
            if (circuitStartButton != null) circuitStartButton.onClick.RemoveAllListeners();
            if (circuitConfigBackButton != null) circuitConfigBackButton.onClick.RemoveAllListeners();
            if (savedCircuitsBackButton != null) savedCircuitsBackButton.onClick.RemoveAllListeners();

            if (profileEditButton != null) profileEditButton.onClick.RemoveAllListeners();
            if (profileBackButton != null) profileBackButton.onClick.RemoveAllListeners();

            if (helpButton != null) helpButton.onClick.RemoveAllListeners();
            if (_workoutFlipCameraButton != null) _workoutFlipCameraButton.onClick.RemoveAllListeners();
            if (guideModal != null) guideModal.OnClosed -= HandleGuideClosed;
            if (startCountdownButton != null) startCountdownButton.onClick.RemoveAllListeners();
            if (skipRestButton != null) skipRestButton.onClick.RemoveAllListeners();
            if (endWorkoutButton != null) endWorkoutButton.onClick.RemoveAllListeners();
            if (rotateAvatarButton != null) rotateAvatarButton.onClick.RemoveAllListeners();

            if (summaryPainSlider != null) summaryPainSlider.onValueChanged.RemoveAllListeners();
            if (retryButton != null) retryButton.onClick.RemoveAllListeners();
            if (backToMenuButton != null) backToMenuButton.onClick.RemoveAllListeners();
            if (summaryChooseExerciseButton != null) summaryChooseExerciseButton.onClick.RemoveAllListeners();
            if (_exitCancelButton != null) _exitCancelButton.onClick.RemoveAllListeners();
            if (_exitConfirmButton != null) _exitConfirmButton.onClick.RemoveAllListeners();
            if (resultsBackButton != null) resultsBackButton.onClick.RemoveAllListeners();
            if (resultsAllFilterButton != null) resultsAllFilterButton.onClick.RemoveAllListeners();
            if (resultsExerciseDropdown != null) resultsExerciseDropdown.onValueChanged.RemoveAllListeners();

            if (settingsBackButton != null) settingsBackButton.onClick.RemoveAllListeners();
            if (showCorrectionBannerToggle != null) showCorrectionBannerToggle.onValueChanged.RemoveAllListeners();
            if (audioFeedbackToggle != null) audioFeedbackToggle.onValueChanged.RemoveAllListeners();
            if (showGhostAvatarToggle != null) showGhostAvatarToggle.onValueChanged.RemoveAllListeners();
            if (showSkeletonToggle != null) showSkeletonToggle.onValueChanged.RemoveAllListeners();
            if (useFrontCameraToggle != null) useFrontCameraToggle.onValueChanged.RemoveAllListeners();
            if (ghostSpeedSlider != null) ghostSpeedSlider.onValueChanged.RemoveAllListeners();
            if (greenThresholdSlider != null) greenThresholdSlider.onValueChanged.RemoveAllListeners();
            if (reminderFreqMinusButton != null) reminderFreqMinusButton.onClick.RemoveAllListeners();
            if (reminderFreqPlusButton != null) reminderFreqPlusButton.onClick.RemoveAllListeners();
            if (onboardingManager != null) onboardingManager.OnOnboardingCompleted -= HandleOnboardingCompleted;
        }

        #endregion

        #region Navigation, Home Goal, Profile & Setup

        public void ShowHome()
        {
            _isPausedByGuide = false;
            RefreshHomeGoalWidget();
            SetState(UIState.Home);
        }

        public void ShowMenu() => ShowHome();

        public void ShowExerciseSelect()
        {
            _hasSelectedExercise = false;
            RefreshExerciseCards();
            RefreshExerciseConfirmButton();
            SetState(UIState.ExerciseSelect);
        }

        private void SelectExerciseInList(ExerciseType exercise)
        {
            _hasSelectedExercise = true;
            _selectedExerciseDraft = exercise;
            RefreshExerciseCards();
            RefreshExerciseConfirmButton();
        }

        private void ConfirmSelectedExercise()
        {
            if (!_hasSelectedExercise)
                return;

            OpenExerciseSetup(_selectedExerciseDraft);
        }

        private void RefreshExerciseConfirmButton()
        {
            if (exerciseConfirmButton != null)
                exerciseConfirmButton.interactable = _hasSelectedExercise;

            if (exerciseConfirmButtonText != null)
            {
                exerciseConfirmButtonText.text = _hasSelectedExercise
                    ? $"Avvia: {GetExerciseDisplayName(_selectedExerciseDraft)}"
                    : "Seleziona un esercizio";
            }
        }

        public void ShowCircuitSetup()
        {
            _circuitItems.Clear();
            _activeCircuitName = "Circuito";
            _draftCircuitExercise = ExerciseType.AirSquat;
            _draftCircuitReps = 10;
            RefreshCircuitStepUI();
            SetState(UIState.CircuitStep);
        }

        public void ShowSavedCircuits()
        {
            PopulateSavedCircuitsList();
            SetState(UIState.SavedCircuits);
        }

        public void ShowProfile()
        {
            PopulateProfilePanel();
            SetState(UIState.Profile);
        }

        public void ReopenOnboarding()
        {
            if (onboardingManager == null)
                return;

            HideAllMainPanels();
            onboardingManager.BeginOnboarding(UserProfile, isEditingProfile: true);
        }

        private void HandleOnboardingCompleted(UserProfileData updatedProfile)
        {
            UserProfile = updatedProfile;
            WorkoutNotificationScheduler.SyncSchedule(UserProfile);
            OnUserProfileUpdated?.Invoke(UserProfile);
            ShowHome();
        }

        public void OpenExerciseSetup(ExerciseType exercise)
        {
            _isCircuitMode = false;
            CurrentExercise = exercise;

            // Default reps / hold seconds adapted to the user's RehabLevel
            if (UserProfile == null)
                UserProfile = UserProfileStore.Load();

            TargetRepsPerSet = IsHoldExercise(exercise)
                ? UserProfile.GetDefaultHoldSecondsForLevel()
                : UserProfile.GetDefaultRepsForLevel();

            if (setupExerciseTitleText != null)
                setupExerciseTitleText.text = GetExerciseDisplayName(exercise);

            RefreshSetupLabels();
            SetState(UIState.ExerciseSetup);
        }

        public void ShowResults()
        {
            _activeResultsFilter = string.Empty;
            if (resultsExerciseDropdown != null)
                resultsExerciseDropdown.SetValueWithoutNotify(0);

            RefreshResultsFilterVisuals();
            PopulateResultsList();
            SetState(UIState.Results);
        }

        public void ShowSettings()
        {
            SyncSettingsUI();
            SetState(UIState.Settings);
        }

        private void RefreshHomeGoalWidget()
        {
            int goalPerWeek = UserProfile != null ? Mathf.Max(1, UserProfile.EffectiveDaysPerWeek) : 3;
            int sessionsThisWeek = CountSessionsThisWeek();
            int streakDays = CalculateConsecutiveDayStreak();

            if (homeWeeklyGoalText != null)
                homeWeeklyGoalText.text = $"Obiettivo Settimanale: {sessionsThisWeek} / {goalPerWeek} sessioni";

            if (homeWeeklyGoalBarFill != null)
            {
                float progress = Mathf.Clamp01(sessionsThisWeek / (float)goalPerWeek);
                RectTransform rt = homeWeeklyGoalBarFill.rectTransform;
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = new Vector2(progress, 1f);
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
            }

            if (homeStreakText != null)
            {
                homeStreakText.text = streakDays == 1
                    ? "Costanza: 1 giorno di fila"
                    : $"Costanza: {streakDays} giorni di fila";
            }
        }

        private void PopulateProfilePanel()
        {
            if (UserProfile == null)
                UserProfile = UserProfileStore.Load();

            EnsureEnhancedProfileUI();

            // 1. Header badge initials + user name
            if (_profileBadgeText != null)
                _profileBadgeText.text = UserProfile.GetUserInitials();

            if (_profileTitleText != null)
            {
                string trimmedName = string.IsNullOrWhiteSpace(UserProfile.userName) ? string.Empty : UserProfile.userName.Trim();
                _profileTitleText.text = string.IsNullOrEmpty(trimmedName)
                    ? "Scheda Riabilitativa"
                    : trimmedName;
            }

            // 2. Mini 3-column progress stats (Sessioni, Costanza, Match Medio)
            int totalSessions = _sessionHistory.Count;
            int streakDays = CalculateConsecutiveDayStreak();
            float avgMatch = 0f;
            if (totalSessions > 0)
            {
                float sum = 0f;
                for (int i = 0; i < totalSessions; i++)
                    sum += _sessionHistory[i].avgMatchPercent;
                avgMatch = sum / totalSessions;
            }

            if (_profileStatSessionsText != null)
                _profileStatSessionsText.text = totalSessions.ToString();
            if (_profileStatStreakText != null)
                _profileStatStreakText.text = streakDays == 1 ? "1 giorno" : $"{streakDays} giorni";
            if (_profileStatMatchText != null)
                _profileStatMatchText.text = totalSessions > 0 ? $"{Mathf.RoundToInt(avgMatch)}%" : "--";

            // 3. Compact info rows (Avatar 3D + Livello, Aree)
            if (profileGenderText != null)
            {
                string g = UserProfile.gender == AvatarGender.Male ? "Uomo" : "Donna";
                string lvl = UserProfile.GetRehabLevelDisplayName();
                profileGenderText.text = $"Avatar 3D: <b>{g}</b>   •   Livello: <b>{lvl}</b>";
            }

            if (profileGoalText != null)
                profileGoalText.gameObject.SetActive(false);

            if (profileAreasText != null)
            {
                if (UserProfile.selectedBodyAreas == null || UserProfile.selectedBodyAreas.Count == 0)
                {
                    profileAreasText.text = "Aree di riabilitazione: Nessuna selezionata";
                }
                else
                {
                    StringBuilder sb = new StringBuilder("Aree di riabilitazione: ");
                    for (int i = 0; i < UserProfile.selectedBodyAreas.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        sb.Append(UserProfileStore.GetBodyAreaDisplayName(UserProfile.selectedBodyAreas[i]));
                    }
                    profileAreasText.text = sb.ToString();
                }
            }

            if (profileLastPainText != null)
                profileLastPainText.gameObject.SetActive(false);

            // 4. Visual 7-day reminder pills + time
            if (_profileReminderHeaderText != null)
            {
                _profileReminderHeaderText.text = UserProfile.notificationsEnabled
                    ? $"Promemoria: <b>{UserProfile.EffectiveDaysPerWeek} gg / sett</b>  •  ore <b>{UserProfile.GetFormattedReminderTime()}</b>"
                    : $"Obiettivo: <b>{UserProfile.EffectiveDaysPerWeek} gg / sett</b>  (Promemoria disattivati)";
            }

            int[] activeDays = UserProfile.GetActiveWeekdays();
            HashSet<int> activeSet = new HashSet<int>(activeDays);
            Color pillActiveBg = new Color(0.11f, 0.67f, 0.56f, 1f);
            Color pillInactiveBg = new Color(0.91f, 0.95f, 0.96f, 1f);
            Color pillInactiveTxt = new Color(0.45f, 0.56f, 0.62f, 1f);

            for (int i = 0; i < 7; i++)
            {
                bool active = UserProfile.notificationsEnabled && activeSet.Contains(i);
                if (_profileDayPillBgs[i] != null)
                    _profileDayPillBgs[i].color = active ? pillActiveBg : pillInactiveBg;
                if (_profileDayPillLabels[i] != null)
                    _profileDayPillLabels[i].color = active ? Color.white : pillInactiveTxt;
            }

            if (_profileExportFeedbackText != null)
                _profileExportFeedbackText.text = string.Empty;
        }

        private void EnsureEnhancedProfileUI()
        {
            if (_profileEnhancedBuilt || profilePanel == null)
                return;

            Transform cardTr = profilePanel.transform.Find("ProfileCard")
                            ?? profilePanel.transform.Find("SafeAreaContainer/ProfileCard");
            if (cardTr == null)
                return;

            _profileEnhancedBuilt = true;
            TMP_FontAsset font = profileGenderText != null ? profileGenderText.font : TMP_Settings.defaultFontAsset;
            Sprite pillSprite = profileEditButton != null ? profileEditButton.GetComponent<Image>()?.sprite : null;

            RectTransform cardRt = cardTr.GetComponent<RectTransform>();
            if (cardRt != null)
                cardRt.sizeDelta = new Vector2(cardRt.sizeDelta.x, 1080f);

            // Locate existing header badge & title texts
            Transform badgeTr = cardTr.Find("ProfileBadge") ?? cardTr.Find("AvatarBadge");
            if (badgeTr != null)
            {
                RectTransform bRt = badgeTr.GetComponent<RectTransform>();
                if (bRt != null) bRt.anchoredPosition = new Vector2(0f, -88f);
                _profileBadgeText = badgeTr.GetComponentInChildren<TMP_Text>(true);
            }
            Transform titleTr = cardTr.Find("ProfileTitle") ?? cardTr.Find("CardTitle");
            if (titleTr != null)
            {
                RectTransform tRt = titleTr.GetComponent<RectTransform>();
                if (tRt != null) tRt.anchoredPosition = new Vector2(0f, -182f);
                _profileTitleText = titleTr.GetComponent<TMP_Text>();
            }
            else
            {
                // Fallback: locate first TMP_Text that says "Scheda Riabilitativa"
                TMP_Text[] cardTexts = cardTr.GetComponentsInChildren<TMP_Text>(true);
                for (int i = 0; i < cardTexts.Length; i++)
                {
                    if (cardTexts[i].text != null && cardTexts[i].text.Contains("Scheda"))
                    {
                        _profileTitleText = cardTexts[i];
                        _profileTitleText.rectTransform.anchoredPosition = new Vector2(0f, -182f);
                    }
                    else if (_profileBadgeText == null && cardTexts[i].text != null && cardTexts[i].text.Trim() == "P")
                    {
                        _profileBadgeText = cardTexts[i];
                        RectTransform parentRt = cardTexts[i].transform.parent as RectTransform;
                        if (parentRt != null && parentRt != cardRt)
                            parentRt.anchoredPosition = new Vector2(0f, -88f);
                    }
                }
            }

            // Mini 3-column stats strip (Sessioni | Costanza | Match Medio)
            GameObject statsStrip = new GameObject("ProfileStatsStrip", typeof(RectTransform), typeof(Image), typeof(HorizontalLayoutGroup));
            statsStrip.transform.SetParent(cardTr, false);
            RectTransform statsRt = statsStrip.GetComponent<RectTransform>();
            statsRt.anchorMin = new Vector2(0.5f, 1f);
            statsRt.anchorMax = new Vector2(0.5f, 1f);
            statsRt.pivot = new Vector2(0.5f, 1f);
            statsRt.anchoredPosition = new Vector2(0f, -245f);
            statsRt.sizeDelta = new Vector2(820f, 134f);

            Image statsBg = statsStrip.GetComponent<Image>();
            statsBg.color = new Color(0.93f, 0.98f, 0.97f, 1f);
            if (pillSprite != null) { statsBg.sprite = pillSprite; statsBg.type = Image.Type.Sliced; }

            HorizontalLayoutGroup statsHlg = statsStrip.GetComponent<HorizontalLayoutGroup>();
            statsHlg.spacing = 12f;
            statsHlg.padding = new RectOffset(14, 14, 14, 14);
            statsHlg.childAlignment = TextAnchor.MiddleCenter;
            statsHlg.childControlWidth = true;
            statsHlg.childControlHeight = true;
            statsHlg.childForceExpandWidth = true;
            statsHlg.childForceExpandHeight = true;

            _profileStatSessionsText = CreateProfileStatColumn(statsStrip.transform, "SESSIONI", "0", font);
            _profileStatStreakText = CreateProfileStatColumn(statsStrip.transform, "COSTANZA", "0 giorni", font);
            _profileStatMatchText = CreateProfileStatColumn(statsStrip.transform, "MATCH MEDIO", "--", font);

            // Compact ProfileInfoBox positioned below stats strip
            Transform infoBox = cardTr.Find("ProfileInfoBox");
            if (infoBox != null)
            {
                RectTransform infoRt = infoBox.GetComponent<RectTransform>();
                if (infoRt != null)
                {
                    infoRt.anchorMin = new Vector2(0.5f, 1f);
                    infoRt.anchorMax = new Vector2(0.5f, 1f);
                    infoRt.pivot = new Vector2(0.5f, 1f);
                    infoRt.anchoredPosition = new Vector2(0f, -405f);
                    infoRt.sizeDelta = new Vector2(820f, 175f);
                }
                VerticalLayoutGroup vlg = infoBox.GetComponent<VerticalLayoutGroup>();
                if (vlg != null) vlg.spacing = 8f;

                if (profileGenderText != null)
                {
                    profileGenderText.richText = true;
                    profileGenderText.rectTransform.sizeDelta = new Vector2(800f, 58f);
                }
                if (profileAreasText != null)
                    profileAreasText.rectTransform.sizeDelta = new Vector2(800f, 88f);
            }

            // Visual 7-day reminder section (header + L Ma Me G V S D pills)
            GameObject remSection = new GameObject("ProfileReminderSection", typeof(RectTransform));
            remSection.transform.SetParent(cardTr, false);
            RectTransform remRt = remSection.GetComponent<RectTransform>();
            remRt.anchorMin = new Vector2(0.5f, 1f);
            remRt.anchorMax = new Vector2(0.5f, 1f);
            remRt.pivot = new Vector2(0.5f, 1f);
            remRt.anchoredPosition = new Vector2(0f, -605f);
            remRt.sizeDelta = new Vector2(820f, 155f);

            GameObject remHeaderGo = new GameObject("ReminderHeader", typeof(RectTransform), typeof(TextMeshProUGUI));
            remHeaderGo.transform.SetParent(remSection.transform, false);
            RectTransform remHeaderRt = remHeaderGo.GetComponent<RectTransform>();
            remHeaderRt.anchorMin = new Vector2(0f, 1f);
            remHeaderRt.anchorMax = new Vector2(1f, 1f);
            remHeaderRt.pivot = new Vector2(0.5f, 1f);
            remHeaderRt.anchoredPosition = Vector2.zero;
            remHeaderRt.sizeDelta = new Vector2(0f, 50f);

            _profileReminderHeaderText = remHeaderGo.GetComponent<TextMeshProUGUI>();
            _profileReminderHeaderText.font = font;
            _profileReminderHeaderText.fontSize = 30f;
            _profileReminderHeaderText.richText = true;
            _profileReminderHeaderText.alignment = TextAlignmentOptions.MidlineLeft;
            _profileReminderHeaderText.color = new Color(0.11f, 0.25f, 0.31f, 1f);

            GameObject daysRow = new GameObject("ReminderDayPills", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            daysRow.transform.SetParent(remSection.transform, false);
            RectTransform daysRt = daysRow.GetComponent<RectTransform>();
            daysRt.anchorMin = new Vector2(0f, 0f);
            daysRt.anchorMax = new Vector2(1f, 0f);
            daysRt.pivot = new Vector2(0.5f, 0f);
            daysRt.anchoredPosition = new Vector2(0f, 6f);
            daysRt.sizeDelta = new Vector2(0f, 84f);

            HorizontalLayoutGroup daysHlg = daysRow.GetComponent<HorizontalLayoutGroup>();
            daysHlg.spacing = 12f;
            daysHlg.childAlignment = TextAnchor.MiddleCenter;
            daysHlg.childControlWidth = true;
            daysHlg.childControlHeight = true;
            daysHlg.childForceExpandWidth = true;
            daysHlg.childForceExpandHeight = true;

            for (int i = 0; i < 7; i++)
            {
                GameObject pillGo = new GameObject($"DayPill_{i}", typeof(RectTransform), typeof(Image));
                pillGo.transform.SetParent(daysRow.transform, false);
                Image pillImg = pillGo.GetComponent<Image>();
                if (pillSprite != null) { pillImg.sprite = pillSprite; pillImg.type = Image.Type.Sliced; }
                _profileDayPillBgs[i] = pillImg;

                GameObject lblGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
                lblGo.transform.SetParent(pillGo.transform, false);
                RectTransform lblRt = lblGo.GetComponent<RectTransform>();
                lblRt.anchorMin = Vector2.zero;
                lblRt.anchorMax = Vector2.one;
                lblRt.offsetMin = Vector2.zero;
                lblRt.offsetMax = Vector2.zero;

                TextMeshProUGUI lbl = lblGo.GetComponent<TextMeshProUGUI>();
                lbl.text = UserProfileData.WeekdayShortLabels[i];
                lbl.font = font;
                lbl.fontSize = 28f;
                lbl.fontStyle = FontStyles.Bold;
                lbl.alignment = TextAlignmentOptions.Center;
                _profileDayPillLabels[i] = lbl;
            }

            // Bottom action row: Modifica Profilo (left) + Esporta Report (right)
            if (profileEditButton != null)
            {
                RectTransform editRt = profileEditButton.GetComponent<RectTransform>();
                if (editRt != null)
                {
                    editRt.anchorMin = new Vector2(0.5f, 0f);
                    editRt.anchorMax = new Vector2(0.5f, 0f);
                    editRt.pivot = new Vector2(0.5f, 0.5f);
                    editRt.anchoredPosition = new Vector2(-205f, 130f);
                    editRt.sizeDelta = new Vector2(390f, 108f);
                }

                GameObject exportGo = Instantiate(profileEditButton.gameObject, profileEditButton.transform.parent);
                exportGo.name = "Btn_ExportReport";
                RectTransform expRt = exportGo.GetComponent<RectTransform>();
                if (expRt != null)
                {
                    expRt.anchorMin = new Vector2(0.5f, 0f);
                    expRt.anchorMax = new Vector2(0.5f, 0f);
                    expRt.pivot = new Vector2(0.5f, 0.5f);
                    expRt.anchoredPosition = new Vector2(205f, 130f);
                    expRt.sizeDelta = new Vector2(390f, 108f);
                }

                Image expImg = exportGo.GetComponent<Image>();
                if (expImg != null)
                    expImg.color = new Color(0.14f, 0.45f, 0.56f, 1f);

                TMP_Text expLbl = exportGo.GetComponentInChildren<TMP_Text>(true);
                if (expLbl != null)
                {
                    expLbl.text = "Esporta Report";
                    expLbl.color = Color.white;
                }

                _profileExportButton = exportGo.GetComponent<Button>();
                if (_profileExportButton != null)
                {
                    _profileExportButton.onClick.RemoveAllListeners();
                    _profileExportButton.onClick.AddListener(ExportPhysioReport);
                }
            }

            // Export feedback line below buttons
            GameObject fbGo = new GameObject("ProfileExportFeedback", typeof(RectTransform), typeof(TextMeshProUGUI));
            fbGo.transform.SetParent(cardTr, false);
            RectTransform fbRt = fbGo.GetComponent<RectTransform>();
            fbRt.anchorMin = new Vector2(0.5f, 0f);
            fbRt.anchorMax = new Vector2(0.5f, 0f);
            fbRt.pivot = new Vector2(0.5f, 0.5f);
            fbRt.anchoredPosition = new Vector2(0f, 44f);
            fbRt.sizeDelta = new Vector2(820f, 44f);

            _profileExportFeedbackText = fbGo.GetComponent<TextMeshProUGUI>();
            _profileExportFeedbackText.font = font;
            _profileExportFeedbackText.fontSize = 24f;
            _profileExportFeedbackText.alignment = TextAlignmentOptions.Center;
            _profileExportFeedbackText.color = new Color(0.09f, 0.58f, 0.48f, 1f);
            _profileExportFeedbackText.text = string.Empty;
        }

        private static TMP_Text CreateProfileStatColumn(Transform parent, string title, string initialValue, TMP_FontAsset font)
        {
            GameObject col = new GameObject($"Stat_{title}", typeof(RectTransform), typeof(VerticalLayoutGroup));
            col.transform.SetParent(parent, false);
            VerticalLayoutGroup vlg = col.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.childAlignment = TextAnchor.MiddleCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            GameObject valGo = new GameObject("Value", typeof(RectTransform), typeof(TextMeshProUGUI));
            valGo.transform.SetParent(col.transform, false);
            TextMeshProUGUI valTxt = valGo.GetComponent<TextMeshProUGUI>();
            valTxt.text = initialValue;
            valTxt.font = font;
            valTxt.fontSize = 40f;
            valTxt.fontStyle = FontStyles.Bold;
            valTxt.alignment = TextAlignmentOptions.Center;
            valTxt.color = new Color(0.08f, 0.53f, 0.46f, 1f);
            LayoutElement valLe = valGo.AddComponent<LayoutElement>();
            valLe.preferredHeight = 52f;

            GameObject titleGo = new GameObject("Title", typeof(RectTransform), typeof(TextMeshProUGUI));
            titleGo.transform.SetParent(col.transform, false);
            TextMeshProUGUI titleTxt = titleGo.GetComponent<TextMeshProUGUI>();
            titleTxt.text = title;
            titleTxt.font = font;
            titleTxt.fontSize = 21f;
            titleTxt.fontStyle = FontStyles.Bold;
            titleTxt.alignment = TextAlignmentOptions.Center;
            titleTxt.color = new Color(0.36f, 0.48f, 0.55f, 1f);
            LayoutElement titleLe = titleGo.AddComponent<LayoutElement>();
            titleLe.preferredHeight = 32f;

            return valTxt;
        }

        private static string EscapeCsvField(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            bool needsQuotes = value.IndexOf(';') >= 0
                            || value.IndexOf('"') >= 0
                            || value.IndexOf('\n') >= 0
                            || value.IndexOf('\r') >= 0;
            return needsQuotes ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
        }

        public void ExportPhysioReport()
        {
            if (UserProfile == null)
                UserProfile = UserProfileStore.Load();

            string patient = string.IsNullOrWhiteSpace(UserProfile.userName) ? "Paziente" : UserProfile.userName.Trim();
            StringBuilder csv = new StringBuilder();
            csv.AppendLine("Data;Esercizio;Ripetizioni;Secondi_Hold;Serie_Completate;Serie_Totali;Durata_Sec;Match_Medio_Pct;Correzioni;Dolore_VAS");
            for (int i = 0; i < _sessionHistory.Count; i++)
            {
                WorkoutSessionRecord r = _sessionHistory[i];
                bool singleHold = IsHoldRecordName(r.exerciseName);
                int csvReps = singleHold ? 0 : r.reps;
                int csvHold = singleHold ? (r.holdSeconds > 0 ? r.holdSeconds : r.reps) : r.holdSeconds;
                string painStr = r.painScore >= 0 ? r.painScore.ToString() : "";
                csv.AppendLine($"{EscapeCsvField(r.timestamp)};{EscapeCsvField(r.exerciseName)};{csvReps};{csvHold};{r.completedSets};{r.totalSets};{Mathf.RoundToInt(r.durationSeconds)};{Mathf.RoundToInt(r.avgMatchPercent)};{r.correctionCount};{painStr}");
            }

            string csvContent = csv.ToString();
            string fileName = $"RehabTrainer_Report_{DateTime.Now:yyyyMMdd_HHmm}.csv";
            string filePath = Path.Combine(Application.persistentDataPath, fileName);
            try
            {
                File.WriteAllText(filePath, csvContent, new UTF8Encoding(true));
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[WorkoutUIManager] Failed to write CSV report: {ex.Message}");
            }

            // Build readable summary text for clipboard / Android Share Sheet
            StringBuilder summary = new StringBuilder();
            summary.AppendLine($"REPORT RIABILITAZIONE — {patient}");
            summary.AppendLine($"Livello: {UserProfile.GetRehabLevelDisplayName()} | Obiettivo: {UserProfile.EffectiveDaysPerWeek} gg/sett");
            summary.AppendLine($"Sessioni totali: {_sessionHistory.Count} | Costanza: {CalculateConsecutiveDayStreak()} giorni");
            summary.AppendLine();
            int count = Mathf.Min(15, _sessionHistory.Count);
            if (count == 0)
            {
                summary.AppendLine("Nessuna sessione registrata finora.");
            }
            else
            {
                summary.AppendLine("Ultime sessioni:");
                for (int i = 0; i < count; i++)
                {
                    WorkoutSessionRecord r = _sessionHistory[i];
                    string pain = r.painScore >= 0 ? $" | Dolore {r.painScore}/10" : string.Empty;
                    string vol = FormatRecordVolumeCompact(r);
                    summary.AppendLine($"• {r.timestamp} — {r.exerciseName}: {r.completedSets}/{r.totalSets} serie, {vol}, Match {Mathf.RoundToInt(r.avgMatchPercent)}%{pain}");
                }
            }

            string shareText = summary.ToString();
            GUIUtility.systemCopyBuffer = shareText;

#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (AndroidJavaClass unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (AndroidJavaObject activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                using (AndroidJavaClass intentClass = new AndroidJavaClass("android.content.Intent"))
                using (AndroidJavaObject intentObj = new AndroidJavaObject("android.content.Intent"))
                {
                    AndroidJavaObject csvUri = TryExportCsvToAndroidDownloads(activity, fileName, csvContent);
                    try
                    {
                        intentObj.Call<AndroidJavaObject>("setAction", intentClass.GetStatic<string>("ACTION_SEND"));
                        intentObj.Call<AndroidJavaObject>("putExtra", intentClass.GetStatic<string>("EXTRA_SUBJECT"), $"Report Rehab TrA.I.ner - {patient}");
                        intentObj.Call<AndroidJavaObject>("putExtra", intentClass.GetStatic<string>("EXTRA_TEXT"), shareText);

                        if (csvUri != null)
                        {
                            intentObj.Call<AndroidJavaObject>("setType", "text/csv");
                            intentObj.Call<AndroidJavaObject>("putExtra", intentClass.GetStatic<string>("EXTRA_STREAM"), csvUri);
                            intentObj.Call<AndroidJavaObject>("addFlags", intentClass.GetStatic<int>("FLAG_GRANT_READ_URI_PERMISSION"));
                        }
                        else
                        {
                            intentObj.Call<AndroidJavaObject>("setType", "text/plain");
                        }

                        using (AndroidJavaObject chooser = intentClass.CallStatic<AndroidJavaObject>("createChooser", intentObj, "Condividi Report Fisioterapista"))
                        {
                            activity.Call("startActivity", chooser);
                        }
                    }
                    finally
                    {
                        csvUri?.Dispose();
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[WorkoutUIManager] Android share intent error: {ex.Message}");
            }
#endif

            if (_profileExportFeedbackText != null)
                _profileExportFeedbackText.text = $"Report esportato e copiato ({fileName})";
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        private static AndroidJavaObject TryExportCsvToAndroidDownloads(AndroidJavaObject activity, string fileName, string csvContent)
        {
            if (activity == null)
                return null;

            try
            {
                using (AndroidJavaClass buildVersion = new AndroidJavaClass("android.os.Build$VERSION"))
                {
                    if (buildVersion.GetStatic<int>("SDK_INT") < 29)
                        return null;
                }

                using (AndroidJavaObject resolver = activity.Call<AndroidJavaObject>("getContentResolver"))
                using (AndroidJavaObject values = new AndroidJavaObject("android.content.ContentValues"))
                using (AndroidJavaClass downloadsClass = new AndroidJavaClass("android.provider.MediaStore$Downloads"))
                using (AndroidJavaObject externalUri = downloadsClass.GetStatic<AndroidJavaObject>("EXTERNAL_CONTENT_URI"))
                {
                    values.Call("put", "_display_name", fileName);
                    values.Call("put", "mime_type", "text/csv");
                    values.Call("put", "relative_path", "Download/RehabTrainer");

                    AndroidJavaObject itemUri = resolver.Call<AndroidJavaObject>("insert", externalUri, values);
                    if (itemUri == null)
                        return null;

                    using (AndroidJavaObject outputStream = resolver.Call<AndroidJavaObject>("openOutputStream", itemUri))
                    {
                        if (outputStream == null)
                        {
                            itemUri.Dispose();
                            return null;
                        }

                        using (AndroidJavaObject writer = new AndroidJavaObject("java.io.OutputStreamWriter", outputStream, "UTF-8"))
                        {
                            writer.Call("write", "\uFEFF" + csvContent);
                            writer.Call("flush");
                        }
                    }

                    return itemUri;
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[WorkoutUIManager] MediaStore CSV export fallback to text share: {ex.Message}");
                return null;
            }
        }
#endif

        /// <summary>
        /// Hides obsolete Settings rows:
        /// - Toggle_CorrectionBanner (text correction banner disabled in favor of 3D skeleton/avatar/arrow)
        /// - Slider_GhostSpeed (avatar now mirrors user movement)
        /// - Toggle_FrontCamera (moved to Workout TopBar next to '?')
        /// - Settings_ReminderFreq (managed directly from Profile / Onboarding)
        /// </summary>
        private void ApplySettingsScreenCleanup()
        {
            if (showCorrectionBannerToggle != null && showCorrectionBannerToggle.transform.parent != null)
                showCorrectionBannerToggle.transform.parent.gameObject.SetActive(false);

            if (ghostSpeedSlider != null && ghostSpeedSlider.transform.parent != null)
                ghostSpeedSlider.transform.parent.gameObject.SetActive(false);

            if (useFrontCameraToggle != null && useFrontCameraToggle.transform.parent != null)
                useFrontCameraToggle.transform.parent.gameObject.SetActive(false);

            if (reminderFreqMinusButton != null && reminderFreqMinusButton.transform.parent != null)
                reminderFreqMinusButton.transform.parent.gameObject.SetActive(false);

            if (settingsPanel != null)
            {
                string[] rowsToHide = { "Toggle_CorrectionBanner", "Toggle_FrontCamera", "Slider_GhostSpeed", "Settings_ReminderFreq" };
                Transform[] allChildren = settingsPanel.GetComponentsInChildren<Transform>(true);
                for (int i = 0; i < allChildren.Length; i++)
                {
                    if (allChildren[i] == null) continue;
                    for (int k = 0; k < rowsToHide.Length; k++)
                    {
                        if (allChildren[i].name == rowsToHide[k])
                            allChildren[i].gameObject.SetActive(false);
                    }
                }
            }
        }

        /// <summary>
        /// Adds a circular Flip Camera button in Workout TopBar right next to the '?' HelpButton.
        /// </summary>
        private void EnsureWorkoutFlipCameraButton()
        {
            if (_workoutFlipCameraButton != null || helpButton == null)
                return;

            Transform parent = helpButton.transform.parent;
            if (parent == null)
                return;

            RectTransform helpRt = helpButton.GetComponent<RectTransform>();
            if (helpRt != null)
                helpRt.anchoredPosition = new Vector2(28f, helpRt.anchoredPosition.y);

            GameObject flipGo = Instantiate(helpButton.gameObject, parent);
            flipGo.name = "FlipCameraButton";

            RectTransform flipRt = flipGo.GetComponent<RectTransform>();
            if (flipRt != null && helpRt != null)
            {
                flipRt.anchorMin = helpRt.anchorMin;
                flipRt.anchorMax = helpRt.anchorMax;
                flipRt.pivot = helpRt.pivot;
                flipRt.sizeDelta = helpRt.sizeDelta;
                flipRt.anchoredPosition = new Vector2(helpRt.anchoredPosition.x + helpRt.sizeDelta.x + 14f, helpRt.anchoredPosition.y);
            }

            // Replace '?' text with crisp procedural camera-flip icon
            TMP_Text oldTxt = flipGo.GetComponentInChildren<TMP_Text>(true);
            if (oldTxt != null)
                oldTxt.gameObject.SetActive(false);

            GameObject iconGo = new GameObject("CameraFlipIcon", typeof(RectTransform), typeof(Image));
            iconGo.transform.SetParent(flipGo.transform, false);
            RectTransform iconRt = iconGo.GetComponent<RectTransform>();
            iconRt.anchorMin = new Vector2(0.5f, 0.5f);
            iconRt.anchorMax = new Vector2(0.5f, 0.5f);
            iconRt.pivot = new Vector2(0.5f, 0.5f);
            iconRt.anchoredPosition = Vector2.zero;
            iconRt.sizeDelta = new Vector2(58f, 58f);

            Image iconImg = iconGo.GetComponent<Image>();
            _flipCameraIconSprite = RehabIconGenerator.CreateCameraFlipIcon(out _flipCameraIconTex);
            iconImg.sprite = _flipCameraIconSprite;
            iconImg.preserveAspect = true;
            iconImg.raycastTarget = false;
            iconImg.color = Color.white;

            _workoutFlipCameraButton = flipGo.GetComponent<Button>();
            if (_workoutFlipCameraButton != null)
                _workoutFlipCameraButton.onClick.RemoveAllListeners();
        }

        public void ToggleWorkoutCameraFacing()
        {
            HandleFrontCameraToggle(!UseFrontCameraEnabled);
        }

        private void RefreshExerciseCards()
        {
            if (exerciseButtons == null)
                return;

            for (int i = 0; i < exerciseButtons.Length; i++)
            {
                Button btn = exerciseButtons[i].button;
                if (btn == null) continue;

                ExerciseType ex = exerciseButtons[i].exercise;
                TMP_Text lbl = btn.GetComponentInChildren<TMP_Text>();
                if (lbl == null) continue;

                string baseName = GetExerciseDisplayName(ex);
                string muscleGroup = GetExerciseMuscleGroup(ex);
                bool recommended = UserProfile != null && UserProfile.IsExerciseRecommended(ex);
                bool selected = _hasSelectedExercise && _selectedExerciseDraft == ex;

                if (exerciseButtons[i].recommendedStarIcon != null)
                    exerciseButtons[i].recommendedStarIcon.SetActive(recommended);

                if (exerciseButtons[i].background != null)
                    exerciseButtons[i].background.color = selected ? new Color(0.76f, 0.96f, 0.90f, 1f) : Color.white;

                lbl.text = recommended
                    ? $"<color=#169E86>{baseName}</color>\n<size=23><color=#1CA892>{muscleGroup}</color></size>"
                    : $"{baseName}\n<size=23><color=#5B7F8E>{muscleGroup}</color></size>";
            }
        }

        private void AdjustReps(int delta)
        {
            if (IsHoldExercise(CurrentExercise))
            {
                int stepDelta = delta * 5;
                TargetRepsPerSet = Mathf.Clamp(TargetRepsPerSet + stepDelta, 5, 180);
            }
            else
            {
                TargetRepsPerSet = Mathf.Clamp(TargetRepsPerSet + delta, 1, 50);
            }
            RefreshSetupLabels();
        }

        private void AdjustSets(int delta)
        {
            TargetSets = Mathf.Clamp(TargetSets + delta, 1, 10);
            RefreshSetupLabels();
        }

        private void AdjustRest(int deltaSeconds)
        {
            RestDurationSeconds = Mathf.Clamp(RestDurationSeconds + deltaSeconds, 5, 180);
            RefreshSetupLabels();
        }

        private void RefreshSetupLabels()
        {
            bool isHold = IsHoldExercise(CurrentExercise);
            if (setupRepsValueText != null)
            {
                setupRepsValueText.text = isHold ? $"{TargetRepsPerSet}s" : TargetRepsPerSet.ToString();
                UpdateStepperRowHeader(setupRepsValueText, isHold ? "Secondi in hold per serie" : "Ripetizioni per serie");
            }

            if (exerciseSetupPanel != null)
            {
                TMP_Text[] setupTexts = exerciseSetupPanel.GetComponentsInChildren<TMP_Text>(true);
                for (int i = 0; i < setupTexts.Length; i++)
                {
                    if (setupTexts[i] != null && setupTexts[i].gameObject.name == "SetupHintText")
                    {
                        setupTexts[i].text = isHold
                            ? "Personalizza secondi in hold, serie e recupero"
                            : "Personalizza ripetizioni, serie e recupero";
                        break;
                    }
                }
            }

            if (setupSetsValueText != null) setupSetsValueText.text = TargetSets.ToString();
            if (setupRestValueText != null) setupRestValueText.text = $"{RestDurationSeconds}s";
        }

        private static void UpdateStepperRowHeader(TMP_Text valueText, string headerText)
        {
            if (valueText == null)
                return;

            // In BuildTestUI.CreateStepperRow: Row -> { "Label", "Controls" -> { MinusBtn, ValueText, PlusBtn } }
            Transform controlsTr = valueText.transform.parent;
            Transform rowTr = controlsTr != null ? controlsTr.parent : null;
            Transform searchRoot = rowTr != null ? rowTr : controlsTr;
            if (searchRoot == null)
                return;

            Transform directLabel = searchRoot.Find("Label");
            if (directLabel != null)
            {
                TMP_Text lbl = directLabel.GetComponent<TMP_Text>();
                if (lbl != null)
                {
                    lbl.text = headerText;
                    return;
                }
            }

            TMP_Text[] rowTexts = searchRoot.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < rowTexts.Length; i++)
            {
                if (rowTexts[i] == valueText)
                    continue;
                string t = rowTexts[i].text ?? string.Empty;
                if (t.IndexOf("Ripetizioni", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.IndexOf("Secondi", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    rowTexts[i].text = headerText;
                    return;
                }
            }
        }

        #endregion

        #region Circuit Mode Setup (2-Step Builder)

        private void SelectDraftCircuitExercise(ExerciseType exercise)
        {
            bool wasHold = IsHoldExercise(_draftCircuitExercise);
            bool nowHold = IsHoldExercise(exercise);
            _draftCircuitExercise = exercise;

            if (nowHold && (!wasHold || _draftCircuitReps < 15))
                _draftCircuitReps = 30;
            else if (!nowHold && (wasHold || _draftCircuitReps > 20))
                _draftCircuitReps = 10;

            RefreshCircuitStepUI();
        }

        private void AdjustDraftCircuitReps(int delta)
        {
            if (IsHoldExercise(_draftCircuitExercise))
            {
                _draftCircuitReps = Mathf.Clamp(_draftCircuitReps + delta * 5, 5, 180);
            }
            else
            {
                _draftCircuitReps = Mathf.Clamp(_draftCircuitReps + delta, 1, 50);
            }
            RefreshCircuitStepUI();
        }

        private void CommitDraftAndNextCircuitExercise()
        {
            _circuitItems.Add(new CircuitItem
            {
                exercise = _draftCircuitExercise,
                reps = _draftCircuitReps
            });

            // Advance draft to the next exercise in the enum for convenience
            int nextIndex = ((int)_draftCircuitExercise + 1) % Enum.GetValues(typeof(ExerciseType)).Length;
            ExerciseType nextEx = (ExerciseType)nextIndex;
            bool nextHold = IsHoldExercise(nextEx);
            if (nextHold && _draftCircuitReps < 15)
                _draftCircuitReps = 30;
            else if (!nextHold && _draftCircuitReps > 20)
                _draftCircuitReps = 10;
            _draftCircuitExercise = nextEx;

            RefreshCircuitStepUI();
            if (animationFX != null && circuitStepPanel != null)
                animationFX.PlayPanelEnter(circuitStepPanel);
        }

        private void GoBackInCircuitStep()
        {
            if (_circuitItems.Count > 0)
            {
                CircuitItem last = _circuitItems[_circuitItems.Count - 1];
                _circuitItems.RemoveAt(_circuitItems.Count - 1);
                _draftCircuitExercise = last.exercise;
                _draftCircuitReps = last.reps;
                RefreshCircuitStepUI();
            }
            else
            {
                ShowExerciseSelect();
            }
        }

        private void FinishCircuitComposition()
        {
            // Commit the currently selected exercise as the last item in the circuit
            _circuitItems.Add(new CircuitItem
            {
                exercise = _draftCircuitExercise,
                reps = _draftCircuitReps
            });

            RefreshCircuitConfigUI();
            SetState(UIState.CircuitConfig);
        }

        private void ReturnToCircuitComposition()
        {
            // Pop the last committed item back into the draft so the user can edit or add more
            if (_circuitItems.Count > 0)
            {
                CircuitItem last = _circuitItems[_circuitItems.Count - 1];
                _circuitItems.RemoveAt(_circuitItems.Count - 1);
                _draftCircuitExercise = last.exercise;
                _draftCircuitReps = last.reps;
            }

            RefreshCircuitStepUI();
            SetState(UIState.CircuitStep);
        }

        private void AdjustCircuitRounds(int delta)
        {
            _circuitRounds = Mathf.Clamp(_circuitRounds + delta, 1, 10);
            RefreshCircuitConfigUI();
        }

        private void AdjustCircuitExRest(int deltaSeconds)
        {
            _circuitRestBetweenExercises = Mathf.Clamp(_circuitRestBetweenExercises + deltaSeconds, 5, 180);
            RefreshCircuitConfigUI();
        }

        private void AdjustCircuitRoundRest(int deltaSeconds)
        {
            _circuitRestBetweenRounds = Mathf.Clamp(_circuitRestBetweenRounds + deltaSeconds, 10, 300);
            RefreshCircuitConfigUI();
        }

        private void RefreshCircuitStepUI()
        {
            int currentNumber = _circuitItems.Count + 1;
            if (circuitStepTitleText != null)
                circuitStepTitleText.text = $"Esercizio #{currentNumber}";

            if (circuitExerciseChips != null)
            {
                for (int i = 0; i < circuitExerciseChips.Length; i++)
                {
                    bool selected = circuitExerciseChips[i].exercise == _draftCircuitExercise;
                    if (circuitExerciseChips[i].background != null)
                        circuitExerciseChips[i].background.color = selected ? activeChipColor : inactiveChipColor;

                    if (circuitExerciseChips[i].label != null)
                    {
                        circuitExerciseChips[i].label.color = selected ? Color.white : darkTextColor;
                        circuitExerciseChips[i].label.text = GetExerciseDisplayName(circuitExerciseChips[i].exercise);
                    }
                }
            }

            bool isDraftHold = IsHoldExercise(_draftCircuitExercise);
            if (circuitStepRepsValueText != null)
            {
                circuitStepRepsValueText.text = isDraftHold ? $"{_draftCircuitReps}s" : _draftCircuitReps.ToString();
                UpdateStepperRowHeader(circuitStepRepsValueText, isDraftHold ? "Secondi in hold" : "Ripetizioni");
            }

            if (circuitAddedListText != null)
            {
                if (_circuitItems.Count == 0)
                {
                    circuitAddedListText.text = isDraftHold
                        ? "Scegli il 1° esercizio e i secondi in hold."
                        : "Scegli il 1° esercizio e le sue ripetizioni.";
                }
                else
                {
                    StringBuilder sb = new StringBuilder("Nel circuito: ");
                    for (int i = 0; i < _circuitItems.Count; i++)
                    {
                        if (i > 0) sb.Append(" → ");
                        string amountStr = IsHoldExercise(_circuitItems[i].exercise)
                            ? $"{_circuitItems[i].reps}s"
                            : _circuitItems[i].reps.ToString();
                        sb.Append($"{GetExerciseDisplayName(_circuitItems[i].exercise)} ({amountStr})");
                    }
                    circuitAddedListText.text = sb.ToString();
                }
            }
        }

        private void RefreshCircuitConfigUI()
        {
            if (circuitRoundsValueText != null) circuitRoundsValueText.text = _circuitRounds.ToString();
            if (circuitExRestValueText != null) circuitExRestValueText.text = $"{_circuitRestBetweenExercises}s";
            if (circuitRoundRestValueText != null) circuitRoundRestValueText.text = $"{_circuitRestBetweenRounds}s";
            if (circuitSaveFeedbackText != null) circuitSaveFeedbackText.text = string.Empty;
            if (saveCircuitModal != null) saveCircuitModal.SetActive(false);

            if (circuitConfigSummaryText != null)
            {
                StringBuilder sb = new StringBuilder($"Circuito ({_circuitItems.Count} esercizi): ");
                for (int i = 0; i < _circuitItems.Count; i++)
                {
                    if (i > 0) sb.Append(" → ");
                    string unitStr = IsHoldExercise(_circuitItems[i].exercise)
                        ? $"{_circuitItems[i].reps}s"
                        : $"×{_circuitItems[i].reps}";
                    sb.Append($"{GetExerciseDisplayName(_circuitItems[i].exercise)} {unitStr}");
                }
                circuitConfigSummaryText.text = sb.ToString();
            }
        }

        private void OpenSaveCircuitModal()
        {
            if (saveCircuitModal == null)
                return;

            if (saveCircuitNameInput != null)
            {
                saveCircuitNameInput.text = $"Circuito {_savedCircuits.Count + 1}";
                saveCircuitNameInput.ActivateInputField();
            }

            saveCircuitModal.SetActive(true);
        }

        private void CloseSaveCircuitModal()
        {
            if (saveCircuitModal != null)
                saveCircuitModal.SetActive(false);
        }

        private void ConfirmSaveCircuit()
        {
            string circuitName = saveCircuitNameInput != null ? saveCircuitNameInput.text.Trim() : string.Empty;
            if (string.IsNullOrEmpty(circuitName))
                circuitName = $"Circuito {_savedCircuits.Count + 1}";

            SavedCircuitData data = new SavedCircuitData
            {
                id = Guid.NewGuid().ToString("N"),
                name = circuitName,
                items = new List<CircuitItem>(_circuitItems),
                rounds = _circuitRounds,
                restBetweenExercises = _circuitRestBetweenExercises,
                restBetweenRounds = _circuitRestBetweenRounds
            };

            _activeCircuitName = circuitName;
            _savedCircuits.Insert(0, data);
            PersistSavedCircuits();
            CloseSaveCircuitModal();

            if (circuitSaveFeedbackText != null)
                circuitSaveFeedbackText.text = $"Salvato: \"{circuitName}\"";
        }

        private void LoadSavedCircuits()
        {
            _savedCircuits.Clear();
            string json = PlayerPrefs.GetString(SavedCircuitsPrefsKey, string.Empty);
            if (string.IsNullOrEmpty(json))
                return;

            try
            {
                SavedCircuitsWrapper wrapper = JsonUtility.FromJson<SavedCircuitsWrapper>(json);
                if (wrapper != null && wrapper.circuits != null)
                    _savedCircuits.AddRange(wrapper.circuits);
            }
            catch (Exception)
            {
                _savedCircuits.Clear();
            }
        }

        private void PersistSavedCircuits()
        {
            SavedCircuitsWrapper wrapper = new SavedCircuitsWrapper { circuits = _savedCircuits };
            PlayerPrefs.SetString(SavedCircuitsPrefsKey, JsonUtility.ToJson(wrapper));
            PlayerPrefs.Save();
        }

        private void PopulateSavedCircuitsList()
        {
            for (int i = 0; i < _spawnedSavedCircuitCards.Count; i++)
            {
                if (_spawnedSavedCircuitCards[i] != null)
                    Destroy(_spawnedSavedCircuitCards[i]);
            }
            _spawnedSavedCircuitCards.Clear();

            bool hasAny = _savedCircuits.Count > 0;
            if (savedCircuitsEmptyState != null)
                savedCircuitsEmptyState.SetActive(!hasAny);

            if (!hasAny || savedCircuitsListContainer == null || savedCircuitCardTemplate == null)
                return;

            for (int i = 0; i < _savedCircuits.Count; i++)
            {
                SavedCircuitData circuit = _savedCircuits[i];
                GameObject card = Instantiate(savedCircuitCardTemplate, savedCircuitsListContainer);
                card.name = $"SavedCircuitCard_{i}";
                card.SetActive(true);
                _spawnedSavedCircuitCards.Add(card);

                TMP_Text nameTxt = card.transform.Find("HeaderRow/CircuitNameText")?.GetComponent<TMP_Text>();
                TMP_Text seqTxt = card.transform.Find("CircuitSequenceText")?.GetComponent<TMP_Text>();
                TMP_Text metaTxt = card.transform.Find("CircuitMetaText")?.GetComponent<TMP_Text>();
                Button startBtn = card.transform.Find("ActionsRow/StartSavedCircuitBtn")?.GetComponent<Button>();
                Button delBtn = card.transform.Find("ActionsRow/DeleteSavedCircuitBtn")?.GetComponent<Button>();

                if (nameTxt != null) nameTxt.text = circuit.name;

                if (seqTxt != null)
                {
                    StringBuilder sb = new StringBuilder();
                    for (int k = 0; k < circuit.items.Count; k++)
                    {
                        if (k > 0) sb.Append(" → ");
                        string unitStr = IsHoldExercise(circuit.items[k].exercise)
                            ? $"{circuit.items[k].reps}s"
                            : $"×{circuit.items[k].reps}";
                        sb.Append($"{GetExerciseDisplayName(circuit.items[k].exercise)} {unitStr}");
                    }
                    seqTxt.text = sb.ToString();
                }

                if (metaTxt != null)
                    metaTxt.text = $"{circuit.rounds} serie  •  Riposo es. {circuit.restBetweenExercises}s  •  Riposo serie {circuit.restBetweenRounds}s";

                if (startBtn != null)
                {
                    SavedCircuitData captured = circuit;
                    startBtn.onClick.AddListener(() => LaunchSavedCircuit(captured));
                }

                if (delBtn != null)
                {
                    string capturedId = circuit.id;
                    delBtn.onClick.AddListener(() => DeleteSavedCircuit(capturedId));
                }
            }
        }

        private void LaunchSavedCircuit(SavedCircuitData circuit)
        {
            if (circuit == null || circuit.items == null || circuit.items.Count == 0)
                return;

            _circuitItems.Clear();
            _circuitItems.AddRange(circuit.items);
            _activeCircuitName = string.IsNullOrWhiteSpace(circuit.name) ? "Circuito" : circuit.name;
            _circuitRounds = Mathf.Clamp(circuit.rounds, 1, 10);
            _circuitRestBetweenExercises = Mathf.Clamp(circuit.restBetweenExercises, 5, 180);
            _circuitRestBetweenRounds = Mathf.Clamp(circuit.restBetweenRounds, 10, 300);

            StartCircuitWorkout();
        }

        private void DeleteSavedCircuit(string id)
        {
            _savedCircuits.RemoveAll(c => c.id == id);
            PersistSavedCircuits();
            PopulateSavedCircuitsList();
        }

        public void StartCircuitWorkout()
        {
            if (_circuitItems.Count == 0)
            {
                _circuitItems.Add(new CircuitItem { exercise = ExerciseType.AirSquat, reps = 10 });
            }

            _isCircuitMode = true;
            _currentCircuitRound = 1;
            _currentCircuitExIndex = 0;

            TargetRepsPerSet = _circuitItems[0].reps;
            TargetSets = _circuitRounds;
            RestDurationSeconds = _circuitRestBetweenExercises;

            StartWorkoutInternal(_circuitItems[0].exercise, isCircuit: true);
        }

        #endregion

        #region Workout Flow (Ready -> 5s Countdown -> Active -> Rest -> Summary)

        public void StartWorkout(ExerciseType exercise)
        {
            StartWorkoutInternal(exercise, isCircuit: false);
        }

        private void RetryLastWorkout()
        {
            if (_isCircuitMode)
                StartCircuitWorkout();
            else
                StartWorkout(CurrentExercise);
        }

        private void StartWorkoutInternal(ExerciseType exercise, bool isCircuit)
        {
            _isCircuitMode = isCircuit;
            CurrentExercise = exercise;
            ActiveSideIndex = 0;
            _isSideSwitchCountdown = false;
            _isPausedByGuide = false;
            ResetSessionStats();

            if (guideModal != null && guideModal.IsOpen)
                guideModal.Close();

            UpdateExerciseTitleLabel();

            UpdateTimerLabel(0f);
            UpdateSetAndRepLabels();

            _currentFillAmount = 1f;
            _targetFillAmount = 1f;
            _targetBarColor = greenColor;

            if (matchBarFill != null)
            {
                matchBarFill.color = greenColor;
                ApplyMatchBarFill(1f);
            }

            if (matchPercentText != null)
                matchPercentText.text = "100%";

            RefreshReadyOverlayText();

            SetCorrectionBanner(false, string.Empty);
            if (rotateAvatarButton != null)
            {
                rotateAvatarButton.gameObject.SetActive(true);
                EnsureOrientationButtonClickable();
                UpdateOrientationButtonLabel();
            }
            SetState(UIState.Workout);
            SetWorkoutPhase(WorkoutPhase.Ready);

            OnExerciseSelected?.Invoke(exercise);
            OnExerciseSideChanged?.Invoke(exercise, ActiveSideIndex);
        }

        public void BeginStartCountdown()
        {
            if (CurrentState != UIState.Workout)
                return;

            _isSideSwitchCountdown = false;
            _countdownRemaining = Mathf.Max(1, startCountdownSeconds);
            SetWorkoutPhase(WorkoutPhase.Countdown);
            UpdateCountdownVisual();
        }

        private void UpdateCountdown(float dt)
        {
            _countdownRemaining -= dt;
            if (_countdownRemaining <= 0f)
            {
                _isSideSwitchCountdown = false;
                BeginActiveSet();
                return;
            }
            UpdateCountdownVisual();
        }

        private void UpdateCountdownVisual()
        {
            int secondsLeft = Mathf.CeilToInt(_countdownRemaining);
            if (countdownNumberText != null)
                countdownNumberText.text = secondsLeft.ToString();

            if (countdownLabelText != null)
            {
                if (_isSideSwitchCountdown && IsTwoSidedExercise(CurrentExercise))
                {
                    countdownLabelText.text = $"Cambio gamba! Riposizionati per la {GetSideDisplayName(ActiveSideIndex)}";
                }
                else if (IsTwoSidedExercise(CurrentExercise))
                {
                    countdownLabelText.text = _isCircuitMode
                        ? $"Preparati — {GetExerciseDisplayName(CurrentExercise)} ({GetSideDisplayName(ActiveSideIndex)}) • Serie {_currentCircuitRound}/{_circuitRounds}"
                        : $"Preparati — {GetSideDisplayName(ActiveSideIndex)} • Serie {CurrentSet} / {TargetSets}";
                }
                else
                {
                    countdownLabelText.text = _isCircuitMode
                        ? $"Preparati — {GetExerciseDisplayName(CurrentExercise)} (Serie {_currentCircuitRound}/{_circuitRounds})"
                        : $"Preparati — Serie {CurrentSet} / {TargetSets}";
                }
            }
        }

        private void BeginActiveSet()
        {
            _currentSetReps = 0;

            if (_isCircuitMode && _currentCircuitExIndex < _circuitItems.Count)
            {
                CircuitItem item = _circuitItems[_currentCircuitExIndex];
                bool exerciseChanged = CurrentExercise != item.exercise;
                CurrentExercise = item.exercise;
                TargetRepsPerSet = item.reps;
                if (exerciseChanged)
                {
                    ActiveSideIndex = 0;
                    OnExerciseSelected?.Invoke(CurrentExercise);
                }
            }

            UpdateExerciseTitleLabel();
            OnExerciseSideChanged?.Invoke(CurrentExercise, ActiveSideIndex);

            UpdateSetAndRepLabels();
            SetCorrectionBanner(false, string.Empty);
            SetWorkoutPhase(WorkoutPhase.Active);

            bool isVeryFirst = _isCircuitMode
                ? (_currentCircuitRound == 1 && _currentCircuitExIndex == 0 && ActiveSideIndex == 0)
                : (CurrentSet == 1 && ActiveSideIndex == 0);
            if (isVeryFirst)
                OnWorkoutStarted?.Invoke(CurrentExercise);

            OnSetStarted?.Invoke(_isCircuitMode ? _currentCircuitRound : CurrentSet, TargetSets);
        }

        private void CompleteCurrentSet()
        {
            if (IsHoldExercise(CurrentExercise))
                _completedSetsHoldSeconds += TargetRepsPerSet;
            else
                _completedSetsReps += TargetRepsPerSet;
            _currentSetReps = 0;
            SetCorrectionBanner(false, string.Empty);

            // Two-sided exercise (e.g. Affondi): after finishing first leg, give a 5-second timer to switch legs
            if (IsTwoSidedExercise(CurrentExercise) && ActiveSideIndex == 0)
            {
                ActiveSideIndex = 1;
                _isSideSwitchCountdown = true;
                UpdateExerciseTitleLabel();
                UpdateSetAndRepLabels();
                OnRestStarted?.Invoke();
                OnExerciseSideChanged?.Invoke(CurrentExercise, ActiveSideIndex);

                _countdownRemaining = SideSwitchCountdownSeconds;
                SetWorkoutPhase(WorkoutPhase.Countdown);
                UpdateCountdownVisual();
                return;
            }

            // Reset to first leg for the next set
            ActiveSideIndex = 0;
            _isSideSwitchCountdown = false;

            if (_isCircuitMode)
            {
                bool hasNextExerciseInRound = _currentCircuitExIndex + 1 < _circuitItems.Count;
                if (hasNextExerciseInRound)
                {
                    _restRemaining = _circuitRestBetweenExercises;
                    SetWorkoutPhase(WorkoutPhase.Rest);
                    UpdateRestVisual();
                    OnRestStarted?.Invoke();
                    return;
                }

                // Completed all exercises in this circuit round
                _completedSetsCount = _currentCircuitRound;
                if (_currentCircuitRound < _circuitRounds)
                {
                    _restRemaining = _circuitRestBetweenRounds;
                    SetWorkoutPhase(WorkoutPhase.Rest);
                    UpdateRestVisual();
                    OnRestStarted?.Invoke();
                    return;
                }

                EndWorkout();
                return;
            }

            _completedSetsCount = CurrentSet;
            if (CurrentSet < TargetSets)
            {
                _restRemaining = RestDurationSeconds;
                SetWorkoutPhase(WorkoutPhase.Rest);
                UpdateRestVisual();
                OnRestStarted?.Invoke();
            }
            else
            {
                EndWorkout();
            }
        }

        private void AdvanceToNextCircuitStep()
        {
            if (_currentCircuitExIndex + 1 < _circuitItems.Count)
            {
                _currentCircuitExIndex++;
            }
            else
            {
                _currentCircuitRound++;
                _currentCircuitExIndex = 0;
            }

            CurrentSet = _currentCircuitRound;
            ActiveSideIndex = 0;
            _isSideSwitchCountdown = false;
            if (_currentCircuitExIndex < _circuitItems.Count)
            {
                CircuitItem nextItem = _circuitItems[_currentCircuitExIndex];
                CurrentExercise = nextItem.exercise;
                TargetRepsPerSet = nextItem.reps;
                UpdateExerciseTitleLabel();
                OnExerciseSelected?.Invoke(CurrentExercise);
                OnExerciseSideChanged?.Invoke(CurrentExercise, ActiveSideIndex);
            }
        }

        private void UpdateRestTimer(float dt)
        {
            _restRemaining -= dt;
            if (_restRemaining <= 0f)
            {
                if (_isCircuitMode)
                    AdvanceToNextCircuitStep();
                else
                    CurrentSet++;

                BeginActiveSet();
                return;
            }
            UpdateRestVisual();
        }

        private void UpdateRestVisual()
        {
            int secs = Mathf.CeilToInt(Mathf.Max(0f, _restRemaining));
            if (restTimerText != null)
                restTimerText.text = FormatDuration(secs);

            if (restNextSetText != null)
            {
                if (_isCircuitMode)
                {
                    if (_currentCircuitExIndex + 1 < _circuitItems.Count)
                    {
                        CircuitItem next = _circuitItems[_currentCircuitExIndex + 1];
                        restNextSetText.text = $"Prossimo: {GetExerciseDisplayName(next.exercise)} ({next.reps} reps)";
                    }
                    else
                    {
                        CircuitItem first = _circuitItems[0];
                        restNextSetText.text = $"Riposo fine serie  •  Serie {_currentCircuitRound + 1}/{_circuitRounds} ({GetExerciseDisplayName(first.exercise)})";
                    }
                }
                else
                {
                    restNextSetText.text = $"Prossima serie: {CurrentSet + 1} / {TargetSets}";
                }
            }
        }

        public void SkipRest()
        {
            if (CurrentState != UIState.Workout || CurrentPhase != WorkoutPhase.Rest)
                return;

            if (_isCircuitMode)
                AdvanceToNextCircuitStep();
            else
                CurrentSet++;

            UpdateExerciseTitleLabel();
            UpdateSetAndRepLabels();
            OnExerciseSideChanged?.Invoke(CurrentExercise, ActiveSideIndex);
            BeginStartCountdown();
        }

        public void EndWorkout()
        {
            if (CurrentState != UIState.Workout)
                return;

            _isPausedByGuide = false;
            if (guideModal != null && guideModal.IsOpen)
                guideModal.Close();

            WorkoutSessionRecord record = BuildSessionRecord();
            _lastSavedRecord = record;
            SaveSessionRecord(record);
            PopulateSummary(record);
            SetState(UIState.Summary);

            OnWorkoutEnded?.Invoke();
        }

        public void UpdateFeedback(ExerciseFeedback feedback)
        {
            if (!IsWorkoutActive)
                return;

            float clampedMatch = Mathf.Clamp(feedback.matchPercent, 0f, 100f);
            int newReps = Mathf.Clamp(feedback.repCount, 0, TargetRepsPerSet);
            bool repIncreased = newReps > _currentSetReps;
            _currentSetReps = newReps;

            _sampleCount++;
            _matchPercentSum += clampedMatch;

            if (feedback.hasError && !_wasInErrorState)
                _errorEventCount++;
            _wasInErrorState = feedback.hasError;

            UpdateSetAndRepLabels();

            if (repIncreased && animationFX != null && repCountText != null)
                animationFX.PlayRepCompletedFX(repCountText.transform, repCounterCardBackground);

            _targetFillAmount = clampedMatch / 100f;
            _targetBarColor = EvaluateMatchColor(clampedMatch);

            if (matchPercentText != null)
                matchPercentText.text = $"{Mathf.RoundToInt(clampedMatch)}%";

            // Text correction phrases disabled (visual feedback handled via 3D skeleton, mirror avatar, and arrow)
            SetCorrectionBanner(false, string.Empty);

            if (_currentSetReps >= TargetRepsPerSet)
                CompleteCurrentSet();
        }

        public void OpenExerciseGuide()
        {
            if (CurrentState != UIState.Workout || guideModal == null)
                return;

            _isPausedByGuide = true;
            guideModal.Open(CurrentExercise);
        }

        public void RequestRotateAvatar() => OnRotateAvatarRequested?.Invoke();
        public void RequestRepositionAvatar() => OnRepositionAvatarRequested?.Invoke();

        /// <summary>
        /// Returns true for floor / side-profile exercises where Landscape orientation gives better body framing.
        /// </summary>
        public static bool IsLandscapeRecommended(ExerciseType exercise)
        {
            return exercise == ExerciseType.PushUp
                || exercise == ExerciseType.Plank
                || exercise == ExerciseType.Situps
                || exercise == ExerciseType.ChildPose
                || exercise == ExerciseType.GluteBridge
                || exercise == ExerciseType.KneesToChest;
        }

        /// <summary>
        /// Returns true for isometric hold exercises measured in valid seconds instead of repetitions.
        /// </summary>
        public static bool IsHoldExercise(ExerciseType exercise)
        {
            return exercise == ExerciseType.Plank
                || exercise == ExerciseType.ChildPose
                || exercise == ExerciseType.GluteBridge
                || exercise == ExerciseType.KneesToChest;
        }

        /// <summary>
        /// Toggles Portrait / Landscape screen orientation during active workout sessions only.
        /// </summary>
        public void ToggleWorkoutOrientation()
        {
            if (CurrentState != UIState.Workout)
                return;

            SetWorkoutLandscapeMode(!_isLandscapeWorkout);
        }

        private void SetWorkoutLandscapeMode(bool landscape)
        {
            _isLandscapeWorkout = landscape;
            Screen.orientation = landscape ? ScreenOrientation.LandscapeLeft : ScreenOrientation.Portrait;
            UpdateOrientationButtonLabel();
            RefreshReadyOverlayText();
            ApplyResponsiveWorkoutLayout(landscape);
        }

        private void UpdateOrientationButtonLabel()
        {
            if (_orientationButtonLabel != null)
            {
                _orientationButtonLabel.text = _isLandscapeWorkout ? "Verticale" : "Orizzontale";
            }
        }

        private void RefreshReadyOverlayText()
        {
            if (readySummaryText != null)
            {
                if (_isCircuitMode)
                {
                    readySummaryText.text = $"Circuito: {_circuitRounds} serie × {_circuitItems.Count} esercizi  •  Riposo {_circuitRestBetweenExercises}s / {_circuitRestBetweenRounds}s";
                }
                else if (IsTwoSidedExercise(CurrentExercise))
                {
                    readySummaryText.text = $"{TargetSets} serie × {TargetRepsPerSet} reps/gamba  •  Cambio 5s  •  Riposo {RestDurationSeconds}s";
                }
                else if (IsHoldExercise(CurrentExercise))
                {
                    readySummaryText.text = $"{TargetSets} serie × {TargetRepsPerSet}s tenuta  •  Riposo {RestDurationSeconds}s";
                }
                else
                {
                    readySummaryText.text = $"{TargetSets} serie × {TargetRepsPerSet} reps  •  Riposo {RestDurationSeconds}s";
                }
            }

            if (_readyHintText != null)
            {
                if (IsLandscapeRecommended(CurrentExercise))
                {
                    if (_isLandscapeWorkout)
                    {
                        _readyHintText.text =
                            "Posizionati di profilo davanti alla fotocamera e premi INIZIA.\n" +
                            "<color=#1E9E6E><b>Modalità Orizzontale attiva:</b> inquadratura ottimale di profilo!</color>";
                    }
                    else
                    {
                        _readyHintText.text =
                            "Posizionati di profilo davanti alla fotocamera e premi INIZIA.\n" +
                            "<color=#0E7C6B><b>Consiglio:</b> per questo esercizio è consigliabile la modalità Orizzontale (premi \"Orizzontale\" in alto a destra).</color>";
                    }

                    if (_readyCardRt != null) _readyCardRt.sizeDelta = new Vector2(840f, 565f);
                    _readyHintText.rectTransform.sizeDelta = new Vector2(740f, 150f);
                }
                else
                {
                    _readyHintText.text = "Posizionati nell'inquadratura e premi il pulsante per avviare il conto alla rovescia di 5 secondi.";
                    if (_readyCardRt != null) _readyCardRt.sizeDelta = new Vector2(840f, 500f);
                    _readyHintText.rectTransform.sizeDelta = new Vector2(740f, 92f);
                }
            }
        }

        private void CacheResponsiveWorkoutRefs()
        {
            _rootCanvasScaler = GetComponent<CanvasScaler>() ?? GetComponentInParent<CanvasScaler>();

            if (rotateAvatarButton != null)
            {
                _orientBtnRt = rotateAvatarButton.GetComponent<RectTransform>();
                _orientationButtonLabel = rotateAvatarButton.GetComponentInChildren<TMP_Text>(true);
                UpdateOrientationButtonLabel();
            }

            if (workoutPanel != null)
            {
                Transform tTop = workoutPanel.transform.Find("TopBar");
                if (tTop != null) _topBarRt = tTop.GetComponent<RectTransform>();

                Transform tRep = workoutPanel.transform.Find("RepCounterCard");
                if (tRep != null) _repCardRt = tRep.GetComponent<RectTransform>();

                Transform tMatch = workoutPanel.transform.Find("MatchBarCard");
                if (tMatch != null) _matchCardRt = tMatch.GetComponent<RectTransform>();
            }

            if (correctionBanner != null) _bannerRt = correctionBanner.GetComponent<RectTransform>();
            if (readyOverlay != null)
            {
                _readyOverlayRt = readyOverlay.GetComponent<RectTransform>();
                Transform readyCard = readyOverlay.transform.Find("ReadyCard");
                if (readyCard != null)
                {
                    _readyCardRt = readyCard.GetComponent<RectTransform>();
                    Transform hint = readyCard.Find("ReadyHint");
                    if (hint != null) _readyHintText = hint.GetComponent<TMP_Text>();
                }
            }
            if (countdownOverlay != null) _countdownOverlayRt = countdownOverlay.GetComponent<RectTransform>();
            if (restOverlay != null) _restOverlayRt = restOverlay.GetComponent<RectTransform>();

            EnsureOrientationButtonClickable();
        }

        private void EnsureOrientationButtonClickable()
        {
            if (rotateAvatarButton == null || workoutPanel == null)
                return;

            // Keep Orientation button above Ready / Countdown / Rest overlays, and below the '?' Guide Modal
            Transform container = rotateAvatarButton.transform.parent;
            Transform guideRoot = guideModal != null ? guideModal.transform : null;
            if (guideRoot != null && guideRoot.parent == container)
            {
                int guideIdx = guideRoot.GetSiblingIndex();
                rotateAvatarButton.transform.SetSiblingIndex(Mathf.Max(0, guideIdx - 1));
            }
            else
            {
                rotateAvatarButton.transform.SetAsLastSibling();
            }
        }

        private void ApplyResponsiveWorkoutLayout(bool landscape)
        {
            _appliedLandscapeLayout = landscape;

            if (_rootCanvasScaler != null)
            {
                _rootCanvasScaler.referenceResolution = landscape ? new Vector2(1920f, 1080f) : new Vector2(1080f, 1920f);
                _rootCanvasScaler.matchWidthOrHeight = landscape ? 1f : 0f;
            }

            float topBarHeight = landscape ? 136f : 195f;
            if (_topBarRt != null)
            {
                _topBarRt.sizeDelta = new Vector2(_topBarRt.sizeDelta.x, topBarHeight);
            }

            if (_readyOverlayRt != null) _readyOverlayRt.offsetMax = new Vector2(0f, -topBarHeight);
            if (_countdownOverlayRt != null) _countdownOverlayRt.offsetMax = new Vector2(0f, -topBarHeight);
            if (_restOverlayRt != null) _restOverlayRt.offsetMax = new Vector2(0f, -topBarHeight);

            if (_repCardRt != null)
            {
                if (landscape)
                {
                    // Prominent rep counter card on the left side in Landscape for easy readability from a distance
                    _repCardRt.anchorMin = new Vector2(0f, 1f);
                    _repCardRt.anchorMax = new Vector2(0f, 1f);
                    _repCardRt.pivot = new Vector2(0f, 1f);
                    _repCardRt.anchoredPosition = new Vector2(36f, -156f);
                    _repCardRt.localScale = new Vector3(1.18f, 1.18f, 1f);
                }
                else
                {
                    _repCardRt.anchorMin = new Vector2(0.5f, 1f);
                    _repCardRt.anchorMax = new Vector2(0.5f, 1f);
                    _repCardRt.pivot = new Vector2(0.5f, 1f);
                    _repCardRt.anchoredPosition = new Vector2(0f, -225f);
                    _repCardRt.localScale = Vector3.one;
                }
            }

            if (_orientBtnRt != null)
            {
                _orientBtnRt.anchoredPosition = landscape ? new Vector2(-32f, -156f) : new Vector2(-36f, -230f);
                _orientBtnRt.localScale = landscape ? new Vector3(0.92f, 0.92f, 1f) : Vector3.one;
            }

            if (_matchCardRt != null)
            {
                _matchCardRt.anchoredPosition = landscape ? new Vector2(0f, 22f) : new Vector2(0f, 110f);
                _matchCardRt.localScale = landscape ? new Vector3(0.72f, 0.72f, 1f) : Vector3.one;
            }

            if (_bannerRt != null)
            {
                _bannerRt.anchoredPosition = landscape ? new Vector2(0f, 165f) : new Vector2(0f, 330f);
                _bannerRt.localScale = landscape ? new Vector3(0.78f, 0.78f, 1f) : Vector3.one;
            }

            if (_readyCardRt != null)
            {
                _readyCardRt.localScale = landscape ? new Vector3(0.86f, 0.86f, 1f) : Vector3.one;
            }

            if (restOverlay != null)
            {
                Transform restCard = restOverlay.transform.Find("RestCard");
                if (restCard != null)
                    restCard.localScale = landscape ? new Vector3(0.85f, 0.85f, 1f) : Vector3.one;
            }

            if (guideModal != null)
            {
                Transform guideCard = guideModal.transform.Find("GuideCard");
                if (guideCard != null)
                    guideCard.localScale = landscape ? new Vector3(0.68f, 0.68f, 1f) : Vector3.one;
            }
        }

        private void HandleGuideClosed() => _isPausedByGuide = false;

        private void SetWorkoutPhase(WorkoutPhase phase)
        {
            CurrentPhase = phase;
            if (readyOverlay != null) readyOverlay.SetActive(phase == WorkoutPhase.Ready);
            if (countdownOverlay != null) countdownOverlay.SetActive(phase == WorkoutPhase.Countdown);
            if (restOverlay != null) restOverlay.SetActive(phase == WorkoutPhase.Rest);
        }

        private void UpdateExerciseTitleLabel()
        {
            if (exerciseTitleText == null)
                return;

            string baseName = GetExerciseDisplayName(CurrentExercise);
            exerciseTitleText.text = IsTwoSidedExercise(CurrentExercise)
                ? $"{baseName} ({(ActiveSideIndex == 1 ? "SX" : "DX")})"
                : baseName;
        }

        private void UpdateSetAndRepLabels()
        {
            if (setCounterText != null)
            {
                string sideSuffix = IsTwoSidedExercise(CurrentExercise)
                    ? (ActiveSideIndex == 1 ? " • SX" : " • DX")
                    : string.Empty;

                setCounterText.text = _isCircuitMode
                    ? $"SERIE {_currentCircuitRound}/{_circuitRounds} • ES. {_currentCircuitExIndex + 1}/{_circuitItems.Count}{sideSuffix}"
                    : $"SERIE {CurrentSet} / {TargetSets}{sideSuffix}";
            }

            if (repCountText != null)
            {
                repCountText.text = IsHoldExercise(CurrentExercise)
                    ? $"{_currentSetReps}s / {TargetRepsPerSet}s"
                    : $"{_currentSetReps} / {TargetRepsPerSet}";
            }
        }

        private void UpdateMatchBarVisual(float dt)
        {
            if (matchBarFill == null)
                return;

            if (barLerpSpeed > 0f)
            {
                float t = 1f - Mathf.Exp(-barLerpSpeed * dt);
                _currentFillAmount = Mathf.Lerp(_currentFillAmount, _targetFillAmount, t);
                matchBarFill.color = Color.Lerp(matchBarFill.color, _targetBarColor, t);
            }
            else
            {
                _currentFillAmount = _targetFillAmount;
                matchBarFill.color = _targetBarColor;
            }

            ApplyMatchBarFill(_currentFillAmount);
        }

        private void ApplyMatchBarFill(float normalizedFill)
        {
            if (matchBarFill == null)
                return;

            float clamped = Mathf.Clamp01(normalizedFill);
            if (matchBarFill.type == Image.Type.Filled)
            {
                matchBarFill.fillAmount = clamped;
            }
            else
            {
                RectTransform rt = matchBarFill.rectTransform;
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = new Vector2(clamped, 1f);
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
            }
        }

        #endregion

        #region Summary (with VAS Pain Score) & Results History (with Stats & Filter)

        private void ResetSessionStats()
        {
            CurrentSet = 1;
            _sessionElapsed = 0f;
            _currentSetReps = 0;
            _completedSetsReps = 0;
            _completedSetsHoldSeconds = 0;
            _completedSetsCount = 0;
            _sampleCount = 0;
            _matchPercentSum = 0d;
            _errorEventCount = 0;
            _wasInErrorState = false;
        }

        private WorkoutSessionRecord BuildSessionRecord()
        {
            float avgMatch = _sampleCount > 0 ? (float)(_matchPercentSum / _sampleCount) : 0f;
            bool currentIsHold = IsHoldExercise(CurrentExercise);
            int dynamicRepsTotal = _completedSetsReps + (currentIsHold ? 0 : _currentSetReps);
            int holdSecondsTotal = _completedSetsHoldSeconds + (currentIsHold ? _currentSetReps : 0);
            int primaryRepsMetric = (!_isCircuitMode && currentIsHold) ? holdSecondsTotal : dynamicRepsTotal;
            DateTime now = DateTime.Now;

            return new WorkoutSessionRecord
            {
                exerciseName = _isCircuitMode ? _activeCircuitName : GetExerciseDisplayName(CurrentExercise),
                reps = primaryRepsMetric,
                holdSeconds = holdSecondsTotal,
                completedSets = _completedSetsCount,
                totalSets = TargetSets,
                durationSeconds = _sessionElapsed,
                avgMatchPercent = avgMatch,
                correctionCount = _errorEventCount,
                painScore = -1,
                timestamp = now.ToString("dd/MM/yyyy  HH:mm"),
                isoDate = now.ToString("yyyy-MM-dd")
            };
        }

        private void PopulateSummary(WorkoutSessionRecord record)
        {
            if (summaryExerciseText != null)
                summaryExerciseText.text = record.exerciseName;

            if (summaryRepsText != null)
            {
                string unit = _isCircuitMode ? "esercizi" : "serie";
                if (!_isCircuitMode && IsHoldExercise(CurrentExercise))
                {
                    int sec = record.holdSeconds > 0 ? record.holdSeconds : record.reps;
                    summaryRepsText.text = $"Secondi in hold: {sec}s  ({record.completedSets}/{record.totalSets} {unit})";
                }
                else if (_isCircuitMode && record.reps > 0 && record.holdSeconds > 0)
                {
                    summaryRepsText.text = $"Ripetizioni: {record.reps}  •  Hold: {record.holdSeconds}s  ({record.completedSets}/{record.totalSets} {unit})";
                }
                else if (_isCircuitMode && record.reps == 0 && record.holdSeconds > 0)
                {
                    summaryRepsText.text = $"Secondi in hold: {record.holdSeconds}s  ({record.completedSets}/{record.totalSets} {unit})";
                }
                else
                {
                    summaryRepsText.text = $"Ripetizioni: {record.reps}  ({record.completedSets}/{record.totalSets} {unit})";
                }
            }

            if (summaryDurationText != null)
                summaryDurationText.text = $"Durata: {FormatDuration(record.durationSeconds)}";

            if (summaryAvgMatchText != null)
            {
                summaryAvgMatchText.text = $"Matching Medio: {record.avgMatchPercent:F1}%";
                summaryAvgMatchText.color = EvaluateMatchColor(record.avgMatchPercent);
            }

            if (summaryErrorsText != null)
                summaryErrorsText.text = $"Correzioni Rilevate: {record.correctionCount}";

            if (summaryPainSlider != null)
                summaryPainSlider.SetValueWithoutNotify(record.painScore >= 0 ? Mathf.Clamp(record.painScore, 0, 10) : 0);

            UpdatePainLabel(record.painScore);
        }

        private void BindPainSliderPointerTrigger()
        {
            if (_painSliderTriggerBound || summaryPainSlider == null)
                return;

            _painSliderTriggerBound = true;
            EventTrigger trigger = summaryPainSlider.GetComponent<EventTrigger>() ?? summaryPainSlider.gameObject.AddComponent<EventTrigger>();
            if (trigger.triggers == null)
                trigger.triggers = new List<EventTrigger.Entry>();

            EventTrigger.Entry pointerDown = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
            pointerDown.callback.AddListener(_ =>
            {
                if (summaryPainSlider != null)
                    HandlePainSliderChanged(summaryPainSlider.value);
            });
            trigger.triggers.Add(pointerDown);
        }

        private void HandlePainSliderChanged(float value)
        {
            int score = Mathf.Clamp(Mathf.RoundToInt(value), 0, 10);
            UpdatePainLabel(score);

            if (_lastSavedRecord != null)
            {
                _lastSavedRecord.painScore = score;
                PersistSessionHistory();
            }
        }

        private void UpdatePainLabel(int score)
        {
            if (summaryPainValueText == null)
                return;

            if (score < 0)
            {
                summaryPainValueText.text = "Dolore percepito (VAS): Non registrato (tocca lo slider 0–10)";
                summaryPainValueText.color = darkTextColor;
                return;
            }

            summaryPainValueText.text = $"Dolore percepito (VAS): {score} / 10 — {GetPainLabel(score)}";
            if (score <= 3)
                summaryPainValueText.color = greenColor;
            else if (score <= 6)
                summaryPainValueText.color = yellowColor;
            else
                summaryPainValueText.color = redColor;
        }

        private static string GetPainLabel(int score)
        {
            if (score == 0) return "Nessun dolore";
            if (score <= 3) return "Lieve";
            if (score <= 6) return "Moderato";
            return "Forte";
        }

        private void SelectAllResultsFilter()
        {
            _activeResultsFilter = string.Empty;
            if (resultsExerciseDropdown != null)
                resultsExerciseDropdown.SetValueWithoutNotify(0);

            RefreshResultsFilterVisuals();
            PopulateResultsList();
        }

        private void HandleResultsDropdownChanged(int optionIndex)
        {
            if (resultsExerciseDropdown == null || optionIndex <= 0 || optionIndex >= resultsExerciseDropdown.options.Count)
            {
                _activeResultsFilter = string.Empty;
            }
            else
            {
                _activeResultsFilter = resultsExerciseDropdown.options[optionIndex].text;
            }

            RefreshResultsFilterVisuals();
            PopulateResultsList();
        }

        private void RefreshResultsFilterVisuals()
        {
            bool isAll = string.IsNullOrEmpty(_activeResultsFilter);
            if (resultsAllFilterBackground != null)
                resultsAllFilterBackground.color = isAll ? activeChipColor : inactiveChipColor;

            if (resultsAllFilterLabel != null)
                resultsAllFilterLabel.color = isAll ? Color.white : darkTextColor;
        }

        private void SaveSessionRecord(WorkoutSessionRecord record)
        {
            _sessionHistory.Insert(0, record);
            if (_sessionHistory.Count > 50)
                _sessionHistory.RemoveRange(50, _sessionHistory.Count - 50);

            PersistSessionHistory();
        }

        private void LoadSessionHistory()
        {
            _sessionHistory.Clear();
            string json = PlayerPrefs.GetString(HistoryPrefsKey, string.Empty);
            if (string.IsNullOrEmpty(json))
                return;

            try
            {
                SessionHistoryWrapper wrapper = JsonUtility.FromJson<SessionHistoryWrapper>(json);
                if (wrapper != null && wrapper.sessions != null)
                    _sessionHistory.AddRange(wrapper.sessions);
            }
            catch (Exception)
            {
                _sessionHistory.Clear();
            }
        }

        private void PersistSessionHistory()
        {
            SessionHistoryWrapper wrapper = new SessionHistoryWrapper { sessions = _sessionHistory };
            PlayerPrefs.SetString(HistoryPrefsKey, JsonUtility.ToJson(wrapper));
            PlayerPrefs.Save();
        }

        private void PopulateResultsList()
        {
            for (int i = 0; i < _spawnedResultCards.Count; i++)
            {
                if (_spawnedResultCards[i] != null)
                    Destroy(_spawnedResultCards[i]);
            }
            _spawnedResultCards.Clear();

            List<WorkoutSessionRecord> filtered = new List<WorkoutSessionRecord>();
            for (int i = 0; i < _sessionHistory.Count; i++)
            {
                WorkoutSessionRecord rec = _sessionHistory[i];
                bool matches;
                if (string.IsNullOrEmpty(_activeResultsFilter))
                {
                    matches = true;
                }
                else if (string.Equals(_activeResultsFilter, "Circuito", StringComparison.OrdinalIgnoreCase))
                {
                    matches = IsCircuitRecordName(rec.exerciseName);
                }
                else
                {
                    matches = string.Equals(rec.exerciseName, _activeResultsFilter, StringComparison.OrdinalIgnoreCase);
                }

                if (matches)
                    filtered.Add(rec);
            }

            // Update Aggregate Stats Card
            int totalSessions = filtered.Count;
            int totalReps = 0;
            double matchSum = 0d;
            for (int i = 0; i < filtered.Count; i++)
            {
                totalReps += filtered[i].reps;
                matchSum += filtered[i].avgMatchPercent;
            }
            float avgMatch = totalSessions > 0 ? (float)(matchSum / totalSessions) : 0f;

            if (resultsTotalSessionsText != null)
                resultsTotalSessionsText.text = totalSessions.ToString();

            if (resultsTotalRepsText != null)
                resultsTotalRepsText.text = totalReps.ToString();

            if (resultsGlobalAvgMatchText != null)
            {
                resultsGlobalAvgMatchText.text = totalSessions > 0 ? $"{avgMatch:F0}%" : "--";
                resultsGlobalAvgMatchText.color = totalSessions > 0 ? EvaluateMatchColor(avgMatch) : darkTextColor;
            }

            bool hasResults = filtered.Count > 0;
            if (resultsEmptyState != null)
                resultsEmptyState.SetActive(!hasResults);

            if (!hasResults || resultsListContainer == null || resultCardTemplate == null)
                return;

            string lastDateGroup = null;

            for (int i = 0; i < filtered.Count; i++)
            {
                WorkoutSessionRecord rec = filtered[i];

                // WhatsApp-style chronological day header on top-left when day changes
                string dayGroup = FormatDayGroupLabel(rec);
                if (resultDateHeaderTemplate != null && !string.Equals(dayGroup, lastDateGroup, StringComparison.Ordinal))
                {
                    lastDateGroup = dayGroup;
                    GameObject dayHeader = Instantiate(resultDateHeaderTemplate, resultsListContainer);
                    dayHeader.name = $"DayHeader_{dayGroup}";
                    dayHeader.SetActive(true);
                    _spawnedResultCards.Add(dayHeader);

                    TMP_Text dayTxt = dayHeader.GetComponentInChildren<TMP_Text>();
                    if (dayTxt != null)
                        dayTxt.text = dayGroup;
                }

                GameObject card = Instantiate(resultCardTemplate, resultsListContainer);
                card.name = $"ResultCard_{i}";
                card.SetActive(true);
                _spawnedResultCards.Add(card);

                TMP_Text headerTxt = card.transform.Find("HeaderRow/CardExerciseText")?.GetComponent<TMP_Text>();
                TMP_Text dateTxt = card.transform.Find("HeaderRow/CardDateText")?.GetComponent<TMP_Text>();
                TMP_Text statsTxt = card.transform.Find("CardStatsText")?.GetComponent<TMP_Text>();
                TMP_Text matchTxt = card.transform.Find("CardMatchText")?.GetComponent<TMP_Text>();

                if (headerTxt != null) headerTxt.text = rec.exerciseName;
                if (dateTxt != null) dateTxt.text = ExtractTimeOnly(rec.timestamp);

                if (statsTxt != null)
                {
                    string setsInfo = rec.totalSets > 0 ? $"  •  Serie: {rec.completedSets}/{rec.totalSets}" : string.Empty;
                    string painInfo = rec.painScore >= 0 ? $"  •  VAS: {rec.painScore}/10" : string.Empty;
                    string metricPrefix = FormatRecordVolumeLabel(rec);
                    statsTxt.text = $"{metricPrefix}{setsInfo}  •  {FormatDuration(rec.durationSeconds)}{painInfo}";
                }

                if (matchTxt != null)
                {
                    matchTxt.text = $"Matching Medio: {rec.avgMatchPercent:F1}%  •  Correzioni: {rec.correctionCount}";
                    matchTxt.color = EvaluateMatchColor(rec.avgMatchPercent);
                }
            }
        }

        private static string FormatRecordVolumeLabel(WorkoutSessionRecord rec)
        {
            if (rec == null) return "Reps: 0";
            if (IsHoldRecordName(rec.exerciseName))
            {
                int sec = rec.holdSeconds > 0 ? rec.holdSeconds : rec.reps;
                return $"Hold: {sec}s";
            }
            if (rec.holdSeconds > 0 && rec.reps > 0)
                return $"Reps: {rec.reps}  •  Hold: {rec.holdSeconds}s";
            if (rec.holdSeconds > 0 && rec.reps == 0)
                return $"Hold: {rec.holdSeconds}s";
            return $"Reps: {rec.reps}";
        }

        private static string FormatRecordVolumeCompact(WorkoutSessionRecord rec)
        {
            if (rec == null) return "0 reps";
            if (IsHoldRecordName(rec.exerciseName))
            {
                int sec = rec.holdSeconds > 0 ? rec.holdSeconds : rec.reps;
                return $"{sec}s hold";
            }
            if (rec.holdSeconds > 0 && rec.reps > 0)
                return $"{rec.reps} reps + {rec.holdSeconds}s hold";
            if (rec.holdSeconds > 0 && rec.reps == 0)
                return $"{rec.holdSeconds}s hold";
            return $"{rec.reps} reps";
        }

        private static bool IsHoldRecordName(string exerciseName)
        {
            if (string.IsNullOrEmpty(exerciseName)) return false;
            foreach (ExerciseType ex in Enum.GetValues(typeof(ExerciseType)))
            {
                if (IsHoldExercise(ex) && string.Equals(exerciseName, GetExerciseDisplayName(ex), StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static bool IsCircuitRecordName(string exerciseName)
        {
            if (string.IsNullOrEmpty(exerciseName)) return false;
            foreach (ExerciseType ex in Enum.GetValues(typeof(ExerciseType)))
            {
                if (string.Equals(exerciseName, GetExerciseDisplayName(ex), StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }

        private static string FormatDayGroupLabel(WorkoutSessionRecord rec)
        {
            if (TryParseRecordDate(rec, out DateTime dt))
            {
                DateTime date = dt.Date;
                if (date == DateTime.Today) return "Oggi";
                if (date == DateTime.Today.AddDays(-1)) return "Ieri";
                return date.ToString("dd/MM/yyyy");
            }
            return "Recenti";
        }

        private static string ExtractTimeOnly(string timestamp)
        {
            if (string.IsNullOrEmpty(timestamp)) return string.Empty;
            int idx = timestamp.LastIndexOf(' ');
            return idx >= 0 && idx + 1 < timestamp.Length ? timestamp.Substring(idx + 1) : timestamp;
        }

        private int CountSessionsThisWeek()
        {
            DateTime today = DateTime.Today;
            int diffFromMonday = ((int)today.DayOfWeek + 6) % 7;
            DateTime weekStart = today.AddDays(-diffFromMonday);

            int count = 0;
            for (int i = 0; i < _sessionHistory.Count; i++)
            {
                if (TryParseRecordDate(_sessionHistory[i], out DateTime dt) && dt.Date >= weekStart)
                    count++;
            }
            return count;
        }

        private int CalculateConsecutiveDayStreak()
        {
            HashSet<DateTime> activeDays = new HashSet<DateTime>();
            for (int i = 0; i < _sessionHistory.Count; i++)
            {
                if (TryParseRecordDate(_sessionHistory[i], out DateTime dt))
                    activeDays.Add(dt.Date);
            }

            if (activeDays.Count == 0)
                return 0;

            DateTime cursor = DateTime.Today;
            if (!activeDays.Contains(cursor))
                cursor = cursor.AddDays(-1);

            int streak = 0;
            while (activeDays.Contains(cursor))
            {
                streak++;
                cursor = cursor.AddDays(-1);
            }
            return streak;
        }

        private int GetLatestPainScore()
        {
            for (int i = 0; i < _sessionHistory.Count; i++)
            {
                if (_sessionHistory[i].painScore >= 0)
                    return _sessionHistory[i].painScore;
            }
            return -1;
        }

        private static bool TryParseRecordDate(WorkoutSessionRecord rec, out DateTime dt)
        {
            if (!string.IsNullOrEmpty(rec.isoDate) &&
                DateTime.TryParseExact(rec.isoDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                return true;

            if (!string.IsNullOrEmpty(rec.timestamp) && rec.timestamp.Length >= 10 &&
                DateTime.TryParseExact(rec.timestamp.Substring(0, 10), "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                return true;

            dt = default;
            return false;
        }

        #endregion

        #region Settings

        private void LoadSettings()
        {
            ShowCorrectionBannerSetting = PlayerPrefs.GetInt(PrefShowCorrectionBanner, 1) == 1;
            AudioFeedbackEnabled = PlayerPrefs.GetInt(PrefAudioFeedback, 1) == 1;
            ShowGhostAvatarEnabled = PlayerPrefs.GetInt(PrefShowGhostAvatar, 1) == 1;
            ShowSkeletonEnabled = PlayerPrefs.GetInt(PrefShowSkeleton, 1) == 1;
            UseFrontCameraEnabled = PlayerPrefs.GetInt(PrefUseFrontCamera, 1) == 1;
            GhostPlaybackSpeed = Mathf.Clamp(PlayerPrefs.GetFloat(PrefGhostSpeed, 1.0f), 0.5f, 1.5f);
            greenThreshold = Mathf.Clamp(PlayerPrefs.GetFloat(PrefGreenThreshold, greenThreshold), 55f, 95f);
        }

        private void SyncSettingsUI()
        {
            if (showCorrectionBannerToggle != null) showCorrectionBannerToggle.SetIsOnWithoutNotify(ShowCorrectionBannerSetting);
            if (audioFeedbackToggle != null) audioFeedbackToggle.SetIsOnWithoutNotify(AudioFeedbackEnabled);
            if (showGhostAvatarToggle != null) showGhostAvatarToggle.SetIsOnWithoutNotify(ShowGhostAvatarEnabled);
            if (showSkeletonToggle != null) showSkeletonToggle.SetIsOnWithoutNotify(ShowSkeletonEnabled);
            if (useFrontCameraToggle != null) useFrontCameraToggle.SetIsOnWithoutNotify(UseFrontCameraEnabled);
            if (ghostSpeedSlider != null) ghostSpeedSlider.SetValueWithoutNotify(Mathf.Round(GhostPlaybackSpeed * 10f));
            if (greenThresholdSlider != null) greenThresholdSlider.SetValueWithoutNotify(greenThreshold);
            UpdateGhostSpeedLabel();
            UpdateGreenThresholdLabel();
            UpdateReminderFreqLabel();
        }

        private void HandleCorrectionBannerToggle(bool isOn)
        {
            ShowCorrectionBannerSetting = isOn;
            PlayerPrefs.SetInt(PrefShowCorrectionBanner, isOn ? 1 : 0);
            PlayerPrefs.Save();
        }

        private void HandleAudioFeedbackToggle(bool isOn)
        {
            AudioFeedbackEnabled = isOn;
            PlayerPrefs.SetInt(PrefAudioFeedback, isOn ? 1 : 0);
            PlayerPrefs.Save();
            OnAudioFeedbackSettingChanged?.Invoke(isOn);
        }

        private void HandleGhostAvatarToggle(bool isOn)
        {
            ShowGhostAvatarEnabled = isOn;
            PlayerPrefs.SetInt(PrefShowGhostAvatar, isOn ? 1 : 0);
            PlayerPrefs.Save();
            OnGhostAvatarSettingChanged?.Invoke(isOn);
        }

        private void HandleSkeletonToggle(bool isOn)
        {
            ShowSkeletonEnabled = isOn;
            PlayerPrefs.SetInt(PrefShowSkeleton, isOn ? 1 : 0);
            PlayerPrefs.Save();
            OnSkeletonVisibilitySettingChanged?.Invoke(isOn);
        }

        private void HandleFrontCameraToggle(bool isOn)
        {
            UseFrontCameraEnabled = isOn;
            PlayerPrefs.SetInt(PrefUseFrontCamera, isOn ? 1 : 0);
            PlayerPrefs.Save();
            OnUseFrontCameraSettingChanged?.Invoke(isOn);
        }

        private void HandleGhostSpeedSlider(float tenthsValue)
        {
            GhostPlaybackSpeed = Mathf.Clamp(Mathf.Round(tenthsValue) / 10f, 0.5f, 1.5f);
            PlayerPrefs.SetFloat(PrefGhostSpeed, GhostPlaybackSpeed);
            PlayerPrefs.Save();
            UpdateGhostSpeedLabel();
            OnGhostSpeedSettingChanged?.Invoke(GhostPlaybackSpeed);
        }

        private void AdjustReminderFrequency(int delta)
        {
            if (UserProfile == null)
                UserProfile = UserProfileStore.Load();

            int newDays = Mathf.Clamp(UserProfile.EffectiveDaysPerWeek + delta, 1, 7);
            UserProfile.notificationFrequency = NotificationFrequency.Custom;
            UserProfile.customDaysPerWeek = newDays;
            // Spread selected weekdays evenly when adjusted from the numeric Settings stepper
            int[] spreadOrder = { 0, 2, 4, 1, 3, 5, 6 }; // L, Me, V, Ma, G, S, D
            UserProfile.customDaysMask = 0;
            for (int i = 0; i < newDays; i++)
                UserProfile.SetCustomDaySelected(spreadOrder[i], true);

            UserProfile.notificationsEnabled = true;
            UserProfileStore.Save(UserProfile);
            WorkoutNotificationScheduler.SyncSchedule(UserProfile);

            UpdateReminderFreqLabel();
            OnUserProfileUpdated?.Invoke(UserProfile);
        }

        private void UpdateGhostSpeedLabel()
        {
            if (ghostSpeedValueText != null)
                ghostSpeedValueText.text = $"{GhostPlaybackSpeed:0.0}x";
        }

        private void UpdateReminderFreqLabel()
        {
            if (reminderFreqValueText == null)
                return;

            int days = UserProfile != null ? UserProfile.EffectiveDaysPerWeek : 3;
            reminderFreqValueText.text = days == 1 ? "1 volta / sett" : $"{days} volte / sett";
        }

        private void HandleGreenThresholdSlider(float value)
        {
            greenThreshold = Mathf.Round(Mathf.Clamp(value, 55f, 95f));
            PlayerPrefs.SetFloat(PrefGreenThreshold, greenThreshold);
            PlayerPrefs.Save();
            UpdateGreenThresholdLabel();
            OnGreenThresholdSettingChanged?.Invoke(greenThreshold);
        }

        private void UpdateGreenThresholdLabel()
        {
            if (greenThresholdValueText != null)
                greenThresholdValueText.text = $"{Mathf.RoundToInt(greenThreshold)}%";
        }

        #endregion

        #region Helpers

        private Color EvaluateMatchColor(float matchPercent)
        {
            if (matchPercent >= greenThreshold) return greenColor;
            if (matchPercent >= yellowThreshold) return yellowColor;
            return redColor;
        }

        private void SetCorrectionBanner(bool visible, string message)
        {
            if (correctionBanner != null && correctionBanner.activeSelf != visible)
                correctionBanner.SetActive(visible);

            if (correctionMessageText != null)
                correctionMessageText.text = message;

            if (correctionBannerBackground != null && visible)
            {
                Color bannerCol = _targetFillAmount * 100f < yellowThreshold ? redColor : yellowColor;
                bannerCol.a = 0.94f;
                correctionBannerBackground.color = bannerCol;
            }
        }

        private void HideAllMainPanels()
        {
            if (homePanel != null) homePanel.SetActive(false);
            if (exerciseSelectPanel != null) exerciseSelectPanel.SetActive(false);
            if (exerciseSetupPanel != null) exerciseSetupPanel.SetActive(false);
            if (circuitStepPanel != null) circuitStepPanel.SetActive(false);
            if (circuitConfigPanel != null) circuitConfigPanel.SetActive(false);
            if (savedCircuitsPanel != null) savedCircuitsPanel.SetActive(false);
            if (profilePanel != null) profilePanel.SetActive(false);
            if (resultsPanel != null) resultsPanel.SetActive(false);
            if (settingsPanel != null) settingsPanel.SetActive(false);
            if (workoutPanel != null) workoutPanel.SetActive(false);
            if (summaryPanel != null) summaryPanel.SetActive(false);
        }

        private void SetState(UIState newState)
        {
            CurrentState = newState;

            // Always return to Portrait mode automatically whenever leaving the Workout screen
            if (newState != UIState.Workout && (_isLandscapeWorkout || _appliedLandscapeLayout))
            {
                _isLandscapeWorkout = false;
                Screen.orientation = ScreenOrientation.Portrait;
                UpdateOrientationButtonLabel();
                ApplyResponsiveWorkoutLayout(false);
            }

            if (homePanel != null) homePanel.SetActive(newState == UIState.Home);
            if (exerciseSelectPanel != null) exerciseSelectPanel.SetActive(newState == UIState.ExerciseSelect);
            if (exerciseSetupPanel != null) exerciseSetupPanel.SetActive(newState == UIState.ExerciseSetup);
            if (circuitStepPanel != null) circuitStepPanel.SetActive(newState == UIState.CircuitStep);
            if (circuitConfigPanel != null) circuitConfigPanel.SetActive(newState == UIState.CircuitConfig);
            if (savedCircuitsPanel != null) savedCircuitsPanel.SetActive(newState == UIState.SavedCircuits);
            if (profilePanel != null) profilePanel.SetActive(newState == UIState.Profile);
            if (resultsPanel != null) resultsPanel.SetActive(newState == UIState.Results);
            if (settingsPanel != null) settingsPanel.SetActive(newState == UIState.Settings);
            if (workoutPanel != null) workoutPanel.SetActive(newState == UIState.Workout);
            if (summaryPanel != null) summaryPanel.SetActive(newState == UIState.Summary);

            GameObject activePanel = GetPanelForState(newState);
            if (animationFX != null && activePanel != null && newState != UIState.Workout)
                animationFX.PlayPanelEnter(activePanel);
        }

        private GameObject GetPanelForState(UIState state)
        {
            switch (state)
            {
                case UIState.Home:           return homePanel;
                case UIState.ExerciseSelect: return exerciseSelectPanel;
                case UIState.ExerciseSetup:  return exerciseSetupPanel;
                case UIState.CircuitStep:    return circuitStepPanel;
                case UIState.CircuitConfig:  return circuitConfigPanel;
                case UIState.SavedCircuits:  return savedCircuitsPanel;
                case UIState.Profile:        return profilePanel;
                case UIState.Results:        return resultsPanel;
                case UIState.Settings:       return settingsPanel;
                case UIState.Workout:        return workoutPanel;
                case UIState.Summary:        return summaryPanel;
                default:                     return null;
            }
        }

        private void UpdateTimerLabel(float elapsedSeconds)
        {
            if (timerText != null)
                timerText.text = FormatDuration(elapsedSeconds);
        }

        private static string FormatDuration(float seconds)
        {
            int totalSeconds = Mathf.Max(0, Mathf.FloorToInt(seconds));
            int mins = totalSeconds / 60;
            int secs = totalSeconds % 60;
            return $"{mins:00}:{secs:00}";
        }

        public static bool IsTwoSidedExercise(ExerciseType exercise)
        {
            return exercise == ExerciseType.Affondi;
        }

        public static string GetSideDisplayName(int sideIndex)
        {
            return sideIndex == 1 ? "Gamba Sinistra" : "Gamba Destra";
        }

        public static string GetExerciseDisplayName(ExerciseType exercise)
        {
            switch (exercise)
            {
                case ExerciseType.AirSquat:        return "Air Squat";
                case ExerciseType.PushUp:          return "Push Up";
                case ExerciseType.Plank:           return "Plank";
                case ExerciseType.Situps:          return "Sit-ups";
                case ExerciseType.KettlebellSwing: return "Kettlebell Swing";
                case ExerciseType.Snatch:          return "Snatch";
                case ExerciseType.Affondi:         return "Affondi";
                case ExerciseType.ChildPose:       return "Child Pose";
                case ExerciseType.GluteBridge:     return "Glute Bridge";
                case ExerciseType.KneesToChest:    return "Knees to Chest";
                default:                           return exercise.ToString();
            }
        }

        public static string GetExerciseMuscleGroup(ExerciseType exercise)
        {
            switch (exercise)
            {
                case ExerciseType.AirSquat:        return "Gambe / Glutei";
                case ExerciseType.PushUp:          return "Petto / Braccia";
                case ExerciseType.Plank:           return "Core / Schiena";
                case ExerciseType.Situps:          return "Addominali";
                case ExerciseType.KettlebellSwing: return "Glutei / Schiena";
                case ExerciseType.Snatch:          return "Spalle / Full Body";
                case ExerciseType.Affondi:         return "Gambe / Glutei";
                case ExerciseType.ChildPose:       return "Schiena / Mobilità";
                case ExerciseType.GluteBridge:     return "Glutei / Lombari";
                case ExerciseType.KneesToChest:    return "Lombari / Flessibilità";
                default:                           return "Riabilitazione";
            }
        }

        #endregion
    }
}
