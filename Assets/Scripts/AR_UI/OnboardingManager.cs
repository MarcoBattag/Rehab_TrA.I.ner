using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

namespace RehabTrainer.AR_UI
{
    /// <summary>
    /// Controls the 4-step first-access onboarding flow:
    /// 1) Avatar Gender selection (M / F)
    /// 2) Mandatory Camera permission
    /// 3) Workout reminder notifications & weekly frequency (2x / 3x / 4x / Custom)
    /// 4) Rehabilitation / focus body areas multi-select
    /// Saves all choices to UserProfileStore (PlayerPrefs).
    /// </summary>
    public class OnboardingManager : MonoBehaviour
    {
        [Serializable]
        public struct BodyAreaChipBinding
        {
            public BodyArea area;
            public Button button;
            public Image background;
            public TMP_Text label;
        }

        [Serializable]
        public struct FrequencyButtonBinding
        {
            public NotificationFrequency frequency;
            public Button button;
            public Image background;
            public TMP_Text label;
        }

        [Header("Root & Top Navigation")]
        [SerializeField] private GameObject onboardingRoot;
        [SerializeField] private Button backButton;
        [SerializeField] private Image progressBarFill;

        [Header("Step 1: Gender Selection")]
        [SerializeField] private GameObject genderStepPanel;
        [SerializeField] private Button maleCardButton;
        [SerializeField] private Image maleCardBackground;
        [SerializeField] private Image maleAvatarImage;
        [SerializeField] private TMP_Text maleLabel;
        [SerializeField] private Button femaleCardButton;
        [SerializeField] private Image femaleCardBackground;
        [SerializeField] private Image femaleAvatarImage;
        [SerializeField] private TMP_Text femaleLabel;
        [SerializeField] private Button genderContinueButton;

        [Header("Step 2: Mandatory Camera Permission")]
        [SerializeField] private GameObject cameraStepPanel;
        [SerializeField] private Button cameraAllowButton;
        [SerializeField] private Button cameraDenyPreviewButton;
        [SerializeField] private TMP_Text cameraStatusText;

        [Header("Step 3: Notifications & Frequency")]
        [SerializeField] private GameObject notificationsStepPanel;
        [SerializeField] private FrequencyButtonBinding[] frequencyButtons;
        [SerializeField] private GameObject customFrequencyRow;
        [SerializeField] private Button customFreqMinusButton;
        [SerializeField] private Button customFreqPlusButton;
        [SerializeField] private TMP_Text customFreqValueText;
        [SerializeField] private Button notificationsAllowButton;
        [SerializeField] private Button notificationsSkipButton;

        [Header("Step 4: Body Areas / Rehab Focus")]
        [SerializeField] private GameObject bodyAreasStepPanel;
        [SerializeField] private BodyAreaChipBinding[] bodyAreaChips;
        [SerializeField] private TMP_Text bodyAreasSummaryText;
        [SerializeField] private Button bodyAreasContinueButton;

        [Header("Visual Colors")]
        [SerializeField] private Color selectedAccentColor = new Color(0.11f, 0.68f, 0.59f, 1f);
        [SerializeField] private Color selectedCardTint = new Color(0.90f, 0.99f, 0.96f, 1f);
        [SerializeField] private Color unselectedCardTint = new Color(0.95f, 0.97f, 0.98f, 1f);
        [SerializeField] private Color selectedAvatarTint = Color.white;
        [SerializeField] private Color unselectedAvatarTint = new Color(0.75f, 0.80f, 0.84f, 0.55f);
        [SerializeField] private Color selectedChipBg = new Color(0.11f, 0.68f, 0.59f, 1f);
        [SerializeField] private Color unselectedChipBg = new Color(0.91f, 0.95f, 0.97f, 1f);
        [SerializeField] private Color darkTextColor = new Color(0.12f, 0.27f, 0.33f, 1f);
        [SerializeField] private Color mutedTextColor = new Color(0.45f, 0.56f, 0.62f, 1f);

        /// <summary>Raised when the user completes onboarding and preferences are saved.</summary>
        public event Action<UserProfileData> OnOnboardingCompleted;

        private UserProfileData _profile;
        private int _currentStep;
        private bool _isEditingProfile;
        private bool _waitingForCameraPermissionReturn;
        private const int TotalSteps = 3;

        // Runtime Time Picker & 7-day Weekday Selector (replaces old fake notification dialog & numeric stepper)
        private static readonly string[] WeekdayShortLabels = { "L", "Ma", "Me", "G", "V", "S", "D" };
        private TMP_Text _hourValueText;
        private TMP_Text _minuteValueText;
        private Button _hourMinusBtn;
        private Button _hourPlusBtn;
        private Button _minuteMinusBtn;
        private Button _minutePlusBtn;
        private readonly Button[] _weekdayButtons = new Button[7];
        private readonly Image[] _weekdayBackgrounds = new Image[7];
        private readonly TMP_Text[] _weekdayLabels = new TMP_Text[7];
        private bool _notifWidgetsBuilt;

        // Runtime Name Input, Rehab Level pills (Step 1) & Body Area Muscle Icons (Step 3)
        private TMP_InputField _nameInputField;
        private readonly Button[] _rehabLevelButtons = new Button[3];
        private readonly Image[] _rehabLevelBackgrounds = new Image[3];
        private readonly TMP_Text[] _rehabLevelLabels = new TMP_Text[3];
        private Image[] _bodyAreaIcons;
        private Sprite[] _bodyAreaNormalSprites;
        private Sprite[] _bodyAreaSelectedSprites;
        private readonly List<Texture2D> _runtimeTextures = new List<Texture2D>();
        private bool _step1AndBodyWidgetsBuilt;

        private void Awake()
        {
            RepairFrequencyButtonBindings();
            BuildTimePickerAndWeekdaySelector();
            BuildNameLevelAndBodyAreaIcons();
            BindControls();
        }

        /// <summary>
        /// Repairs serialized NotificationFrequency enum indices in existing scenes where enumValueIndex
        /// shifted Custom (0) onto the first button ("2 volte / sett").
        /// </summary>
        private void RepairFrequencyButtonBindings()
        {
            if (frequencyButtons == null)
                return;

            for (int i = 0; i < frequencyButtons.Length; i++)
            {
                string txt = frequencyButtons[i].label != null ? frequencyButtons[i].label.text : string.Empty;
                if (string.IsNullOrEmpty(txt))
                    continue;

                string lower = txt.ToLowerInvariant();
                if (lower.Contains("2"))
                    frequencyButtons[i].frequency = NotificationFrequency.TwoPerWeek;
                else if (lower.Contains("3"))
                    frequencyButtons[i].frequency = NotificationFrequency.ThreePerWeek;
                else if (lower.Contains("4"))
                    frequencyButtons[i].frequency = NotificationFrequency.FourPerWeek;
                else if (lower.Contains("person"))
                    frequencyButtons[i].frequency = NotificationFrequency.Custom;
            }
        }

        private void OnDestroy()
        {
            UnbindControls();

            if (_bodyAreaNormalSprites != null)
            {
                for (int i = 0; i < _bodyAreaNormalSprites.Length; i++)
                {
                    if (_bodyAreaNormalSprites[i] != null)
                        Destroy(_bodyAreaNormalSprites[i]);
                }
                _bodyAreaNormalSprites = null;
            }

            if (_bodyAreaSelectedSprites != null)
            {
                for (int i = 0; i < _bodyAreaSelectedSprites.Length; i++)
                {
                    if (_bodyAreaSelectedSprites[i] != null)
                        Destroy(_bodyAreaSelectedSprites[i]);
                }
                _bodyAreaSelectedSprites = null;
            }

            for (int i = 0; i < _runtimeTextures.Count; i++)
            {
                if (_runtimeTextures[i] != null)
                    Destroy(_runtimeTextures[i]);
            }
            _runtimeTextures.Clear();
        }

        /// <summary>
        /// Opens the onboarding flow starting from Step 1 (Gender), pre-loaded with existing saved choices.
        /// When <paramref name="isEditingProfile"/> is true (from Profile -> Modifica Profilo),
        /// the native Android camera permission prompt is skipped completely.
        /// </summary>
        public void BeginOnboarding(UserProfileData existingProfile = null, bool isEditingProfile = false)
        {
            _isEditingProfile = isEditingProfile;
            _waitingForCameraPermissionReturn = false;
            _profile = existingProfile != null ? existingProfile : UserProfileStore.Load();
            if (_profile.selectedBodyAreas == null)
                _profile.selectedBodyAreas = new List<BodyArea>();
            if (_profile.customDaysPerWeek < 1 || _profile.customDaysPerWeek > 7)
                _profile.customDaysPerWeek = 3;
            if (_profile.customDaysMask <= 0)
                _profile.customDaysMask = 0b0010101; // L, Me, V
            _profile.reminderHour = Mathf.Clamp(_profile.reminderHour, 0, 23);
            _profile.reminderMinute = Mathf.Clamp(_profile.reminderMinute, 0, 55);

            if (onboardingRoot != null)
                onboardingRoot.SetActive(true);

            if (cameraStepPanel != null)
                cameraStepPanel.SetActive(false);

            RefreshGenderVisuals();
            RefreshNameAndLevelVisuals();
            RefreshFrequencyVisuals();
            RefreshTimePickerVisuals();
            RefreshBodyAreaVisuals();

            if (cameraStatusText != null)
                cameraStatusText.text = string.Empty;

            ShowStep(0);
        }

        private void OnApplicationFocus(bool hasFocus)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (hasFocus && _waitingForCameraPermissionReturn && onboardingRoot != null && onboardingRoot.activeInHierarchy)
            {
                if (Permission.HasUserAuthorizedPermission(Permission.Camera))
                {
                    _waitingForCameraPermissionReturn = false;
                    OnCameraPermissionGranted();
                }
            }
#endif
        }

        public void Hide()
        {
            if (onboardingRoot != null)
                onboardingRoot.SetActive(false);
        }

        #region Binding

        private void BindControls()
        {
            if (backButton != null)
                backButton.onClick.AddListener(GoBack);

            // Step 1
            if (maleCardButton != null)
                maleCardButton.onClick.AddListener(() => SelectGender(AvatarGender.Male));

            if (femaleCardButton != null)
                femaleCardButton.onClick.AddListener(() => SelectGender(AvatarGender.Female));

            if (_nameInputField != null)
                _nameInputField.onValueChanged.AddListener(HandleNameInputChanged);

            for (int i = 0; i < _rehabLevelButtons.Length; i++)
            {
                RehabLevel lvl = (RehabLevel)i;
                if (_rehabLevelButtons[i] != null)
                    _rehabLevelButtons[i].onClick.AddListener(() => SelectRehabLevel(lvl));
            }

            if (genderContinueButton != null)
                genderContinueButton.onClick.AddListener(HandleGenderContinue);

            // Step 2
            if (cameraAllowButton != null)
                cameraAllowButton.onClick.AddListener(RequestCameraPermissionAndContinue);

            if (cameraDenyPreviewButton != null)
                cameraDenyPreviewButton.onClick.AddListener(HandleCameraDeniedFeedback);

            // Step 3
            if (frequencyButtons != null)
            {
                for (int i = 0; i < frequencyButtons.Length; i++)
                {
                    NotificationFrequency freq = frequencyButtons[i].frequency;
                    if (frequencyButtons[i].button != null)
                        frequencyButtons[i].button.onClick.AddListener(() => SelectFrequency(freq));
                }
            }

            if (customFreqMinusButton != null)
                customFreqMinusButton.onClick.AddListener(() => AdjustCustomDays(-1));

            if (customFreqPlusButton != null)
                customFreqPlusButton.onClick.AddListener(() => AdjustCustomDays(1));

            if (notificationsAllowButton != null)
                notificationsAllowButton.onClick.AddListener(() => HandleNotificationsChoice(true));

            if (notificationsSkipButton != null)
                notificationsSkipButton.onClick.AddListener(() => HandleNotificationsChoice(false));

            if (_hourMinusBtn != null) _hourMinusBtn.onClick.AddListener(() => AdjustReminderHour(-1));
            if (_hourPlusBtn != null) _hourPlusBtn.onClick.AddListener(() => AdjustReminderHour(1));
            if (_minuteMinusBtn != null) _minuteMinusBtn.onClick.AddListener(() => AdjustReminderMinute(-5));
            if (_minutePlusBtn != null) _minutePlusBtn.onClick.AddListener(() => AdjustReminderMinute(5));

            for (int i = 0; i < _weekdayButtons.Length; i++)
            {
                int dayIndex = i;
                if (_weekdayButtons[i] != null)
                    _weekdayButtons[i].onClick.AddListener(() => ToggleCustomWeekday(dayIndex));
            }

            // Step 4
            if (bodyAreaChips != null)
            {
                for (int i = 0; i < bodyAreaChips.Length; i++)
                {
                    BodyArea area = bodyAreaChips[i].area;
                    if (bodyAreaChips[i].button != null)
                        bodyAreaChips[i].button.onClick.AddListener(() => ToggleBodyArea(area));
                }
            }

            if (bodyAreasContinueButton != null)
                bodyAreasContinueButton.onClick.AddListener(CompleteOnboarding);
        }

        private void UnbindControls()
        {
            if (backButton != null) backButton.onClick.RemoveListener(GoBack);
            if (maleCardButton != null) maleCardButton.onClick.RemoveAllListeners();
            if (femaleCardButton != null) femaleCardButton.onClick.RemoveAllListeners();
            if (_nameInputField != null) _nameInputField.onValueChanged.RemoveAllListeners();
            for (int i = 0; i < _rehabLevelButtons.Length; i++)
            {
                if (_rehabLevelButtons[i] != null)
                    _rehabLevelButtons[i].onClick.RemoveAllListeners();
            }
            if (genderContinueButton != null) genderContinueButton.onClick.RemoveAllListeners();
            if (cameraAllowButton != null) cameraAllowButton.onClick.RemoveListener(RequestCameraPermissionAndContinue);
            if (cameraDenyPreviewButton != null) cameraDenyPreviewButton.onClick.RemoveListener(HandleCameraDeniedFeedback);

            if (frequencyButtons != null)
            {
                for (int i = 0; i < frequencyButtons.Length; i++)
                {
                    if (frequencyButtons[i].button != null)
                        frequencyButtons[i].button.onClick.RemoveAllListeners();
                }
            }

            if (customFreqMinusButton != null) customFreqMinusButton.onClick.RemoveAllListeners();
            if (customFreqPlusButton != null) customFreqPlusButton.onClick.RemoveAllListeners();
            if (notificationsAllowButton != null) notificationsAllowButton.onClick.RemoveAllListeners();
            if (notificationsSkipButton != null) notificationsSkipButton.onClick.RemoveAllListeners();

            if (_hourMinusBtn != null) _hourMinusBtn.onClick.RemoveAllListeners();
            if (_hourPlusBtn != null) _hourPlusBtn.onClick.RemoveAllListeners();
            if (_minuteMinusBtn != null) _minuteMinusBtn.onClick.RemoveAllListeners();
            if (_minutePlusBtn != null) _minutePlusBtn.onClick.RemoveAllListeners();
            for (int i = 0; i < _weekdayButtons.Length; i++)
            {
                if (_weekdayButtons[i] != null)
                    _weekdayButtons[i].onClick.RemoveAllListeners();
            }

            if (bodyAreaChips != null)
            {
                for (int i = 0; i < bodyAreaChips.Length; i++)
                {
                    if (bodyAreaChips[i].button != null)
                        bodyAreaChips[i].button.onClick.RemoveAllListeners();
                }
            }

            if (bodyAreasContinueButton != null) bodyAreasContinueButton.onClick.RemoveListener(CompleteOnboarding);
        }

        #endregion

        #region Step Navigation

        private void ShowStep(int stepIndex)
        {
            _currentStep = Mathf.Clamp(stepIndex, 0, TotalSteps - 1);

            if (genderStepPanel != null) genderStepPanel.SetActive(_currentStep == 0);
            if (cameraStepPanel != null) cameraStepPanel.SetActive(false); // Replaced by native Android permission popup on first launch
            if (notificationsStepPanel != null) notificationsStepPanel.SetActive(_currentStep == 1);
            if (bodyAreasStepPanel != null) bodyAreasStepPanel.SetActive(_currentStep == 2);

            if (backButton != null)
                backButton.gameObject.SetActive(_currentStep > 0);

            if (progressBarFill != null)
            {
                // Avoid 9-slice horizontal pinching on the thin 16px progress bar track
                if (progressBarFill.type == Image.Type.Sliced)
                    progressBarFill.type = Image.Type.Simple;
                if (progressBarFill.transform.parent != null)
                {
                    Image trackImg = progressBarFill.transform.parent.GetComponent<Image>();
                    if (trackImg != null && trackImg.type == Image.Type.Sliced)
                        trackImg.type = Image.Type.Simple;
                }

                float progress = (_currentStep + 1f) / TotalSteps;
                RectTransform rt = progressBarFill.rectTransform;
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = new Vector2(progress, 1f);
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
            }
        }

        private void GoBack()
        {
            if (_currentStep > 0)
                ShowStep(_currentStep - 1);
        }

        /// <summary>
        /// Steps back inside onboarding if not on the first step.
        /// Returns true if a step back was performed, false if already on Step 0.
        /// </summary>
        public bool TryGoBack()
        {
            if (_currentStep > 0)
            {
                ShowStep(_currentStep - 1);
                return true;
            }
            return false;
        }

        #endregion

        #region Step 1: Gender

        private void SelectGender(AvatarGender gender)
        {
            _profile.gender = gender;
            RefreshGenderVisuals();
        }

        private void RefreshGenderVisuals()
        {
            bool isMale = _profile.gender == AvatarGender.Male;

            if (maleCardBackground != null)
                maleCardBackground.color = isMale ? selectedCardTint : unselectedCardTint;

            if (femaleCardBackground != null)
                femaleCardBackground.color = !isMale ? selectedCardTint : unselectedCardTint;

            if (maleAvatarImage != null)
                maleAvatarImage.color = isMale ? selectedAvatarTint : unselectedAvatarTint;

            if (femaleAvatarImage != null)
                femaleAvatarImage.color = !isMale ? selectedAvatarTint : unselectedAvatarTint;

            if (maleCardButton != null)
                maleCardButton.transform.localScale = isMale ? Vector3.one * 1.04f : Vector3.one * 0.95f;

            if (femaleCardButton != null)
                femaleCardButton.transform.localScale = !isMale ? Vector3.one * 1.04f : Vector3.one * 0.95f;

            if (maleLabel != null)
                maleLabel.color = isMale ? darkTextColor : mutedTextColor;

            if (femaleLabel != null)
                femaleLabel.color = !isMale ? darkTextColor : mutedTextColor;
        }

        private void HandleNameInputChanged(string value)
        {
            if (_profile != null)
                _profile.userName = value != null ? value.Trim() : string.Empty;
        }

        private void SelectRehabLevel(RehabLevel level)
        {
            if (_profile == null) return;
            _profile.rehabLevel = level;
            RefreshNameAndLevelVisuals();
        }

        private void RefreshNameAndLevelVisuals()
        {
            if (_profile == null) return;

            if (_nameInputField != null)
                _nameInputField.SetTextWithoutNotify(_profile.userName ?? string.Empty);

            for (int i = 0; i < 3; i++)
            {
                bool selected = (int)_profile.rehabLevel == i;
                if (_rehabLevelBackgrounds[i] != null)
                    _rehabLevelBackgrounds[i].color = selected ? selectedChipBg : unselectedChipBg;
                if (_rehabLevelLabels[i] != null)
                    _rehabLevelLabels[i].color = selected ? Color.white : darkTextColor;
            }
        }

        private void BuildNameLevelAndBodyAreaIcons()
        {
            if (_step1AndBodyWidgetsBuilt)
                return;
            _step1AndBodyWidgetsBuilt = true;

            TMP_FontAsset sharedFont = maleLabel != null ? maleLabel.font : (customFreqValueText != null ? customFreqValueText.font : null);
            Sprite pillSprite = (frequencyButtons != null && frequencyButtons.Length > 0 && frequencyButtons[0].background != null)
                ? frequencyButtons[0].background.sprite
                : null;
            Sprite cardSprite = maleCardBackground != null ? maleCardBackground.sprite : pillSprite;

            // 1. Add compact Name Input + Rehab Level selector on Step 1 (Gender)
            if (genderStepPanel != null)
            {
                Transform genderRowTr = genderStepPanel.transform.Find("GenderCardsRow");
                if (genderRowTr != null)
                {
                    RectTransform gRowRt = genderRowTr.GetComponent<RectTransform>();
                    if (gRowRt != null)
                    {
                        gRowRt.anchoredPosition = new Vector2(0f, 155f);
                        gRowRt.localScale = new Vector3(0.84f, 0.84f, 1f);
                    }
                }

                // Name Input Card
                GameObject nameCard = new GameObject("NameInputCard", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(TMP_InputField));
                nameCard.transform.SetParent(genderStepPanel.transform, false);
                RectTransform ncRt = nameCard.GetComponent<RectTransform>();
                ncRt.anchorMin = new Vector2(0.5f, 0f); ncRt.anchorMax = new Vector2(0.5f, 0f); ncRt.pivot = new Vector2(0.5f, 0f);
                ncRt.anchoredPosition = new Vector2(0f, 430f);
                ncRt.sizeDelta = new Vector2(820f, 96f);

                Image ncBg = nameCard.GetComponent<Image>();
                if (cardSprite != null) { ncBg.sprite = cardSprite; ncBg.type = Image.Type.Sliced; }
                ncBg.color = Color.white;

                GameObject textArea = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D));
                textArea.transform.SetParent(nameCard.transform, false);
                RectTransform taRt = textArea.GetComponent<RectTransform>();
                taRt.anchorMin = Vector2.zero; taRt.anchorMax = Vector2.one;
                taRt.offsetMin = new Vector2(32f, 10f); taRt.offsetMax = new Vector2(-32f, -10f);

                TMP_Text placeholder = CreateRuntimeTMP("Placeholder", textArea.transform, sharedFont, "Il tuo nome (opzionale)", 30f, FontStyles.Italic, mutedTextColor);
                placeholder.alignment = TextAlignmentOptions.MidlineLeft;
                placeholder.rectTransform.anchorMin = Vector2.zero; placeholder.rectTransform.anchorMax = Vector2.one;
                placeholder.rectTransform.offsetMin = Vector2.zero; placeholder.rectTransform.offsetMax = Vector2.zero;

                TMP_Text inputText = CreateRuntimeTMP("Text", textArea.transform, sharedFont, string.Empty, 32f, FontStyles.Bold, darkTextColor);
                inputText.alignment = TextAlignmentOptions.MidlineLeft;
                inputText.rectTransform.anchorMin = Vector2.zero; inputText.rectTransform.anchorMax = Vector2.one;
                inputText.rectTransform.offsetMin = Vector2.zero; inputText.rectTransform.offsetMax = Vector2.zero;

                _nameInputField = nameCard.GetComponent<TMP_InputField>();
                _nameInputField.textViewport = taRt;
                _nameInputField.textComponent = inputText;
                _nameInputField.placeholder = placeholder;
                _nameInputField.characterLimit = 24;

                // Rehab Level Title + 3 Pills
                TMP_Text lvlTitle = CreateRuntimeTMP("RehabLevelTitle", genderStepPanel.transform, sharedFont, "Livello riabilitazione", 28f, FontStyles.Bold, darkTextColor);
                lvlTitle.rectTransform.anchorMin = new Vector2(0.5f, 0f); lvlTitle.rectTransform.anchorMax = new Vector2(0.5f, 0f); lvlTitle.rectTransform.pivot = new Vector2(0.5f, 0f);
                lvlTitle.rectTransform.anchoredPosition = new Vector2(0f, 366f);
                lvlTitle.rectTransform.sizeDelta = new Vector2(820f, 44f);

                GameObject lvlRow = new GameObject("RehabLevelRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                lvlRow.transform.SetParent(genderStepPanel.transform, false);
                RectTransform lrRt = lvlRow.GetComponent<RectTransform>();
                lrRt.anchorMin = new Vector2(0.5f, 0f); lrRt.anchorMax = new Vector2(0.5f, 0f); lrRt.pivot = new Vector2(0.5f, 0f);
                lrRt.anchoredPosition = new Vector2(0f, 272f);
                lrRt.sizeDelta = new Vector2(820f, 84f);

                HorizontalLayoutGroup lrHlg = lvlRow.GetComponent<HorizontalLayoutGroup>();
                lrHlg.spacing = 16f;
                lrHlg.childAlignment = TextAnchor.MiddleCenter;
                lrHlg.childControlWidth = true;
                lrHlg.childControlHeight = true;
                lrHlg.childForceExpandWidth = true;
                lrHlg.childForceExpandHeight = true;

                string[] levelNames = { "Iniziale", "Intermedio", "Avanzato" };
                for (int i = 0; i < 3; i++)
                {
                    GameObject bGo = new GameObject($"LevelBtn_{levelNames[i]}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
                    bGo.transform.SetParent(lvlRow.transform, false);
                    Image bImg = bGo.GetComponent<Image>();
                    if (pillSprite != null) { bImg.sprite = pillSprite; bImg.type = Image.Type.Sliced; }
                    bImg.color = unselectedChipBg;

                    TMP_Text bLbl = CreateRuntimeTMP("Label", bGo.transform, sharedFont, levelNames[i], 28f, FontStyles.Bold, darkTextColor);
                    bLbl.rectTransform.anchorMin = Vector2.zero; bLbl.rectTransform.anchorMax = Vector2.one;
                    bLbl.rectTransform.offsetMin = Vector2.zero; bLbl.rectTransform.offsetMax = Vector2.zero;

                    _rehabLevelButtons[i] = bGo.GetComponent<Button>();
                    _rehabLevelBackgrounds[i] = bImg;
                    _rehabLevelLabels[i] = bLbl;
                }
            }

            // 2. Add anatomical muscle silhouette icons inside each Body Area pill button
            if (bodyAreaChips != null && bodyAreaChips.Length > 0)
            {
                _bodyAreaIcons = new Image[bodyAreaChips.Length];
                _bodyAreaNormalSprites = new Sprite[bodyAreaChips.Length];
                _bodyAreaSelectedSprites = new Sprite[bodyAreaChips.Length];

                for (int i = 0; i < bodyAreaChips.Length; i++)
                {
                    Button btn = bodyAreaChips[i].button;
                    if (btn == null) continue;

                    Sprite normalSpr = RehabIconGenerator.CreateBodyAreaIcon(bodyAreaChips[i].area, false, out Texture2D texN);
                    Sprite selectedSpr = RehabIconGenerator.CreateBodyAreaIcon(bodyAreaChips[i].area, true, out Texture2D texS);
                    _runtimeTextures.Add(texN);
                    _runtimeTextures.Add(texS);
                    _bodyAreaNormalSprites[i] = normalSpr;
                    _bodyAreaSelectedSprites[i] = selectedSpr;

                    GameObject iconGo = new GameObject("MuscleIcon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                    iconGo.transform.SetParent(btn.transform, false);
                    RectTransform iRt = iconGo.GetComponent<RectTransform>();
                    iRt.anchorMin = new Vector2(0f, 0.5f);
                    iRt.anchorMax = new Vector2(0f, 0.5f);
                    iRt.pivot = new Vector2(0f, 0.5f);
                    iRt.anchoredPosition = new Vector2(22f, 0f);
                    iRt.sizeDelta = new Vector2(68f, 68f);

                    Image iconImg = iconGo.GetComponent<Image>();
                    iconImg.sprite = normalSpr;
                    iconImg.preserveAspect = true;
                    iconImg.raycastTarget = false;
                    _bodyAreaIcons[i] = iconImg;

                    // Shift label neatly to the right of the anatomical icon
                    if (bodyAreaChips[i].label != null)
                    {
                        RectTransform lblRt = bodyAreaChips[i].label.rectTransform;
                        lblRt.offsetMin = new Vector2(96f, lblRt.offsetMin.y);
                        lblRt.offsetMax = new Vector2(-18f, lblRt.offsetMax.y);
                        bodyAreaChips[i].label.alignment = TextAlignmentOptions.MidlineLeft;
                    }
                }
            }
        }

        #endregion

        #region Step 2: Camera Permission (Mandatory)

        private void HandleGenderContinue()
        {
            // When editing profile, skip the camera permission prompt completely
            if (_isEditingProfile)
            {
                ShowStep(1);
                return;
            }

            RequestCameraPermissionAndContinue();
        }

        private void RequestCameraPermissionAndContinue()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (Permission.HasUserAuthorizedPermission(Permission.Camera))
            {
                OnCameraPermissionGranted();
                return;
            }

            _waitingForCameraPermissionReturn = true;
            var callbacks = new PermissionCallbacks();
            callbacks.PermissionGranted += _ =>
            {
                _waitingForCameraPermissionReturn = false;
                OnCameraPermissionGranted();
            };
            callbacks.PermissionDenied += _ =>
            {
                _waitingForCameraPermissionReturn = false;
                HandleCameraDeniedFeedback();
            };
            callbacks.PermissionDeniedAndDontAskAgain += _ =>
            {
                HandleCameraDeniedFeedback();
                OpenAndroidAppSettings();
            };
            Permission.RequestUserPermission(Permission.Camera, callbacks);
#else
            OnCameraPermissionGranted();
#endif
        }

        private void OnCameraPermissionGranted()
        {
            _profile.cameraPermissionGranted = true;
            if (cameraStatusText != null)
                cameraStatusText.text = string.Empty;

            // Restart CameraFrameProvider (Module 1) now that Android Camera permission is granted
            RehabTrainer.AI.CameraFrameProvider camProvider = FindFirstObjectByType<RehabTrainer.AI.CameraFrameProvider>(FindObjectsInactive.Include);
            if (camProvider != null)
            {
                if (!camProvider.gameObject.activeSelf)
                    camProvider.gameObject.SetActive(true);
                if (!camProvider.enabled)
                    camProvider.enabled = true;
                camProvider.EnsureRunning();
            }

            ShowStep(1);
        }

        private void HandleCameraDeniedFeedback()
        {
            _profile.cameraPermissionGranted = false;
            if (cameraStatusText != null)
                cameraStatusText.text = "Il permesso della fotocamera è obbligatorio per tracciare la postura in AR.";
        }

        private static void OpenAndroidAppSettings()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var currentActivity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var uriClass = new AndroidJavaClass("android.net.Uri"))
                using (var uri = uriClass.CallStatic<AndroidJavaObject>("fromParts", "package", Application.identifier, null))
                using (var intent = new AndroidJavaObject("android.content.Intent", "android.settings.APPLICATION_DETAILS_SETTINGS", uri))
                {
                    intent.Call<AndroidJavaObject>("addCategory", "android.intent.category.DEFAULT");
                    intent.Call<AndroidJavaObject>("setFlags", 0x10000000); // FLAG_ACTIVITY_NEW_TASK
                    currentActivity.Call("startActivity", intent);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[OnboardingManager] Impossibile aprire le impostazioni Android: {ex.Message}");
            }
#endif
        }

        #endregion

        #region Step 3: Notifications & Frequency

        private void SelectFrequency(NotificationFrequency freq)
        {
            _profile.notificationFrequency = freq;
            RefreshFrequencyVisuals();
        }

        private void AdjustCustomDays(int delta)
        {
            _profile.customDaysPerWeek = Mathf.Clamp(_profile.customDaysPerWeek + delta, 1, 7);
            RefreshFrequencyVisuals();
        }

        private void RefreshFrequencyVisuals()
        {
            if (frequencyButtons != null)
            {
                for (int i = 0; i < frequencyButtons.Length; i++)
                {
                    bool selected = frequencyButtons[i].frequency == _profile.notificationFrequency;
                    if (frequencyButtons[i].background != null)
                        frequencyButtons[i].background.color = selected ? selectedChipBg : unselectedChipBg;

                    if (frequencyButtons[i].label != null)
                        frequencyButtons[i].label.color = selected ? Color.white : darkTextColor;
                }
            }

            bool isCustom = _profile.notificationFrequency == NotificationFrequency.Custom;
            if (customFrequencyRow != null)
                customFrequencyRow.SetActive(isCustom);

            for (int i = 0; i < 7; i++)
            {
                bool daySelected = _profile != null && _profile.IsCustomDaySelected(i);
                if (_weekdayBackgrounds[i] != null)
                    _weekdayBackgrounds[i].color = daySelected ? selectedChipBg : unselectedChipBg;
                if (_weekdayLabels[i] != null)
                    _weekdayLabels[i].color = daySelected ? Color.white : darkTextColor;
            }
        }

        private void AdjustReminderHour(int delta)
        {
            if (_profile == null) return;
            _profile.reminderHour = (_profile.reminderHour + delta + 24) % 24;
            RefreshTimePickerVisuals();
        }

        private void AdjustReminderMinute(int delta)
        {
            if (_profile == null) return;
            int total = _profile.reminderMinute + delta;
            if (total < 0) total = 55;
            else if (total >= 60) total = 0;
            _profile.reminderMinute = total;
            RefreshTimePickerVisuals();
        }

        private void ToggleCustomWeekday(int dayIndex)
        {
            if (_profile == null) return;
            bool currentlySelected = _profile.IsCustomDaySelected(dayIndex);
            // Always keep at least 1 day active
            if (currentlySelected && _profile.CountSelectedCustomDays() <= 1)
                return;

            _profile.SetCustomDaySelected(dayIndex, !currentlySelected);
            RefreshFrequencyVisuals();
        }

        private void RefreshTimePickerVisuals()
        {
            if (_profile == null) return;
            if (_hourValueText != null) _hourValueText.text = $"{Mathf.Clamp(_profile.reminderHour, 0, 23):00}";
            if (_minuteValueText != null) _minuteValueText.text = $"{Mathf.Clamp(_profile.reminderMinute, 0, 59):00}";
        }

        private void BuildTimePickerAndWeekdaySelector()
        {
            if (_notifWidgetsBuilt || notificationsStepPanel == null)
                return;

            _notifWidgetsBuilt = true;

            TMP_FontAsset sharedFont = customFreqValueText != null ? customFreqValueText.font : null;
            if (sharedFont == null && frequencyButtons != null && frequencyButtons.Length > 0 && frequencyButtons[0].label != null)
                sharedFont = frequencyButtons[0].label.font;

            Sprite pillSprite = (frequencyButtons != null && frequencyButtons.Length > 0 && frequencyButtons[0].background != null)
                ? frequencyButtons[0].background.sprite
                : null;

            // 1. Transform the old fake "NotificationPreviewCard" into a clean Reminder Time Picker Card
            Transform previewCardTr = notificationsStepPanel.transform.Find("NotificationPreviewCard");
            if (previewCardTr != null)
            {
                for (int i = 0; i < previewCardTr.childCount; i++)
                {
                    previewCardTr.GetChild(i).gameObject.SetActive(false);
                }

                // Header
                TMP_Text hdr = CreateRuntimeTMP("TimePickerTitle", previewCardTr, sharedFont, "Orario del promemoria", 36f, FontStyles.Bold, darkTextColor);
                RectTransform hdrRt = hdr.rectTransform;
                hdrRt.anchorMin = new Vector2(0.5f, 1f); hdrRt.anchorMax = new Vector2(0.5f, 1f); hdrRt.pivot = new Vector2(0.5f, 1f);
                hdrRt.anchoredPosition = new Vector2(0f, -34f);
                hdrRt.sizeDelta = new Vector2(760f, 52f);

                // Subtitle
                TMP_Text sub = CreateRuntimeTMP("TimePickerSub", previewCardTr, sharedFont, "Scegli a che ora ricevere la notifica", 26f, FontStyles.Normal, mutedTextColor);
                RectTransform subRt = sub.rectTransform;
                subRt.anchorMin = new Vector2(0.5f, 1f); subRt.anchorMax = new Vector2(0.5f, 1f); subRt.pivot = new Vector2(0.5f, 1f);
                subRt.anchoredPosition = new Vector2(0f, -92f);
                subRt.sizeDelta = new Vector2(760f, 40f);

                // Time Picker Row: [ -  18  + ]  :  [ -  00  + ]
                GameObject rowGo = new GameObject("TimeSteppersRow", typeof(RectTransform));
                rowGo.transform.SetParent(previewCardTr, false);
                RectTransform rowRt = rowGo.GetComponent<RectTransform>();
                rowRt.anchorMin = new Vector2(0.5f, 0f); rowRt.anchorMax = new Vector2(0.5f, 0f); rowRt.pivot = new Vector2(0.5f, 0f);
                rowRt.anchoredPosition = new Vector2(0f, 56f);
                rowRt.sizeDelta = new Vector2(760f, 180f);

                // Labels above Ore / Minuti
                TMP_Text oreLbl = CreateRuntimeTMP("HoursLabel", rowGo.transform, sharedFont, "ORE", 22f, FontStyles.Bold, mutedTextColor);
                oreLbl.rectTransform.anchorMin = new Vector2(0.5f, 1f); oreLbl.rectTransform.anchorMax = new Vector2(0.5f, 1f); oreLbl.rectTransform.pivot = new Vector2(0.5f, 1f);
                oreLbl.rectTransform.anchoredPosition = new Vector2(-190f, -4f);
                oreLbl.rectTransform.sizeDelta = new Vector2(260f, 34f);

                TMP_Text minLbl = CreateRuntimeTMP("MinutesLabel", rowGo.transform, sharedFont, "MINUTI", 22f, FontStyles.Bold, mutedTextColor);
                minLbl.rectTransform.anchorMin = new Vector2(0.5f, 1f); minLbl.rectTransform.anchorMax = new Vector2(0.5f, 1f); minLbl.rectTransform.pivot = new Vector2(0.5f, 1f);
                minLbl.rectTransform.anchoredPosition = new Vector2(190f, -4f);
                minLbl.rectTransform.sizeDelta = new Vector2(260f, 34f);

                // Hour stepper
                BuildTimeUnitStepper(rowGo.transform, sharedFont, -190f, "18", out _hourMinusBtn, out _hourValueText, out _hourPlusBtn);

                // Colon separator
                TMP_Text colon = CreateRuntimeTMP("TimeColon", rowGo.transform, sharedFont, ":", 64f, FontStyles.Bold, selectedAccentColor);
                colon.rectTransform.anchorMin = new Vector2(0.5f, 0.5f); colon.rectTransform.anchorMax = new Vector2(0.5f, 0.5f); colon.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                colon.rectTransform.anchoredPosition = new Vector2(0f, -14f);
                colon.rectTransform.sizeDelta = new Vector2(56f, 96f);

                // Minute stepper
                BuildTimeUnitStepper(rowGo.transform, sharedFont, 190f, "00", out _minuteMinusBtn, out _minuteValueText, out _minutePlusBtn);
            }

            // 2. Transform CustomFrequencyRow into the 7 Weekday Toggle Buttons (L, Ma, Me, G, V, S, D)
            if (customFrequencyRow != null)
            {
                RectTransform cfRt = customFrequencyRow.GetComponent<RectTransform>();
                if (cfRt != null)
                {
                    cfRt.sizeDelta = new Vector2(860f, 128f);
                }

                for (int i = 0; i < customFrequencyRow.transform.childCount; i++)
                {
                    customFrequencyRow.transform.GetChild(i).gameObject.SetActive(false);
                }

                GameObject daysContainer = new GameObject("WeekdayButtonsRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
                daysContainer.transform.SetParent(customFrequencyRow.transform, false);
                RectTransform dcRt = daysContainer.GetComponent<RectTransform>();
                dcRt.anchorMin = Vector2.zero; dcRt.anchorMax = Vector2.one;
                dcRt.offsetMin = new Vector2(18f, 16f); dcRt.offsetMax = new Vector2(-18f, -16f);

                HorizontalLayoutGroup hlg = daysContainer.GetComponent<HorizontalLayoutGroup>();
                hlg.spacing = 12f;
                hlg.childAlignment = TextAnchor.MiddleCenter;
                hlg.childControlWidth = true;
                hlg.childControlHeight = true;
                hlg.childForceExpandWidth = true;
                hlg.childForceExpandHeight = true;

                for (int i = 0; i < 7; i++)
                {
                    GameObject btnGo = new GameObject($"DayBtn_{WeekdayShortLabels[i]}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
                    btnGo.transform.SetParent(daysContainer.transform, false);

                    Image bg = btnGo.GetComponent<Image>();
                    if (pillSprite != null)
                    {
                        bg.sprite = pillSprite;
                        bg.type = Image.Type.Sliced;
                    }
                    bg.color = unselectedChipBg;

                    TMP_Text lbl = CreateRuntimeTMP("Label", btnGo.transform, sharedFont, WeekdayShortLabels[i], 30f, FontStyles.Bold, darkTextColor);
                    lbl.rectTransform.anchorMin = Vector2.zero; lbl.rectTransform.anchorMax = Vector2.one;
                    lbl.rectTransform.offsetMin = Vector2.zero; lbl.rectTransform.offsetMax = Vector2.zero;

                    _weekdayButtons[i] = btnGo.GetComponent<Button>();
                    _weekdayBackgrounds[i] = bg;
                    _weekdayLabels[i] = lbl;
                }
            }
        }

        private void BuildTimeUnitStepper(
            Transform parent,
            TMP_FontAsset font,
            float centerX,
            string defaultVal,
            out Button minusBtn,
            out TMP_Text valText,
            out Button plusBtn)
        {
            minusBtn = null;
            plusBtn = null;

            GameObject group = new GameObject("UnitStepper", typeof(RectTransform));
            group.transform.SetParent(parent, false);
            RectTransform gRt = group.GetComponent<RectTransform>();
            gRt.anchorMin = new Vector2(0.5f, 0.5f); gRt.anchorMax = new Vector2(0.5f, 0.5f); gRt.pivot = new Vector2(0.5f, 0.5f);
            gRt.anchoredPosition = new Vector2(centerX, -14f);
            gRt.sizeDelta = new Vector2(310f, 100f);

            if (customFreqMinusButton != null)
            {
                GameObject mGo = Instantiate(customFreqMinusButton.gameObject, group.transform);
                mGo.name = "MinusBtn";
                mGo.SetActive(true);
                RectTransform mRt = mGo.GetComponent<RectTransform>();
                mRt.anchorMin = new Vector2(0f, 0.5f); mRt.anchorMax = new Vector2(0f, 0.5f); mRt.pivot = new Vector2(0f, 0.5f);
                mRt.anchoredPosition = new Vector2(4f, 0f);
                mRt.sizeDelta = new Vector2(82f, 82f);
                minusBtn = mGo.GetComponent<Button>();
                minusBtn.onClick.RemoveAllListeners();
            }

            valText = CreateRuntimeTMP("Value", group.transform, font, defaultVal, 58f, FontStyles.Bold, darkTextColor);
            valText.rectTransform.anchorMin = new Vector2(0.5f, 0.5f); valText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f); valText.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            valText.rectTransform.anchoredPosition = Vector2.zero;
            valText.rectTransform.sizeDelta = new Vector2(130f, 92f);

            if (customFreqPlusButton != null)
            {
                GameObject pGo = Instantiate(customFreqPlusButton.gameObject, group.transform);
                pGo.name = "PlusBtn";
                pGo.SetActive(true);
                RectTransform pRt = pGo.GetComponent<RectTransform>();
                pRt.anchorMin = new Vector2(1f, 0.5f); pRt.anchorMax = new Vector2(1f, 0.5f); pRt.pivot = new Vector2(1f, 0.5f);
                pRt.anchoredPosition = new Vector2(-4f, 0f);
                pRt.sizeDelta = new Vector2(82f, 82f);
                plusBtn = pGo.GetComponent<Button>();
                plusBtn.onClick.RemoveAllListeners();
            }
        }

        private static TMP_Text CreateRuntimeTMP(string name, Transform parent, TMP_FontAsset font, string text, float size, FontStyles style, Color color)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            TMP_Text tmp = go.GetComponent<TMP_Text>();
            if (font != null) tmp.font = font;
            tmp.text = text;
            tmp.fontSize = size;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;
            return tmp;
        }

        private void HandleNotificationsChoice(bool enable)
        {
            if (!enable)
            {
                _profile.notificationsEnabled = false;
                UserProfileStore.Save(_profile);
                WorkoutNotificationScheduler.CancelAll();
                ShowStep(2);
                return;
            }

            // Trigger the classic native Android notification permission dialog and schedule real local notifications
            WorkoutNotificationScheduler.RequestNativePermission(granted =>
            {
                _profile.notificationsEnabled = granted;
                UserProfileStore.Save(_profile);
                WorkoutNotificationScheduler.SyncSchedule(_profile);
                ShowStep(2);
            });
        }

        #endregion

        #region Step 4: Body Areas / Rehab Focus

        private void ToggleBodyArea(BodyArea area)
        {
            if (area == BodyArea.FullBody)
            {
                if (_profile.selectedBodyAreas.Contains(BodyArea.FullBody))
                {
                    _profile.selectedBodyAreas.Remove(BodyArea.FullBody);
                }
                else
                {
                    _profile.selectedBodyAreas.Clear();
                    _profile.selectedBodyAreas.Add(BodyArea.FullBody);
                }
            }
            else
            {
                _profile.selectedBodyAreas.Remove(BodyArea.FullBody);
                if (_profile.selectedBodyAreas.Contains(area))
                    _profile.selectedBodyAreas.Remove(area);
                else
                    _profile.selectedBodyAreas.Add(area);
            }

            RefreshBodyAreaVisuals();
        }

        private void RefreshBodyAreaVisuals()
        {
            if (bodyAreaChips != null)
            {
                for (int i = 0; i < bodyAreaChips.Length; i++)
                {
                    bool selected = _profile.HasArea(bodyAreaChips[i].area);
                    if (bodyAreaChips[i].background != null)
                        bodyAreaChips[i].background.color = selected ? selectedChipBg : unselectedChipBg;

                    if (bodyAreaChips[i].label != null)
                        bodyAreaChips[i].label.color = selected ? Color.white : darkTextColor;

                    if (_bodyAreaIcons != null && i < _bodyAreaIcons.Length && _bodyAreaIcons[i] != null)
                    {
                        _bodyAreaIcons[i].sprite = selected ? _bodyAreaSelectedSprites[i] : _bodyAreaNormalSprites[i];
                    }
                }
            }

            if (bodyAreasSummaryText != null)
            {
                if (_profile.selectedBodyAreas.Count == 0)
                {
                    bodyAreasSummaryText.text = "Nessuna area selezionata (puoi modificare in seguito dal Profilo).";
                }
                else
                {
                    StringBuilder sb = new StringBuilder("Aree selezionate: ");
                    for (int i = 0; i < _profile.selectedBodyAreas.Count; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        sb.Append(UserProfileStore.GetBodyAreaDisplayName(_profile.selectedBodyAreas[i]));
                    }
                    bodyAreasSummaryText.text = sb.ToString();
                }
            }
        }

        private void CompleteOnboarding()
        {
            _profile.onboardingCompleted = true;
            UserProfileStore.Save(_profile);
            Hide();
            OnOnboardingCompleted?.Invoke(_profile);
        }

        #endregion
    }
}
