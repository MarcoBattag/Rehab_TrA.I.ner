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
        private const int TotalSteps = 4;

        private void Awake()
        {
            RepairFrequencyButtonBindings();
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
        }

        /// <summary>
        /// Opens the onboarding flow starting from Step 1 (Gender), pre-loaded with existing saved choices.
        /// </summary>
        public void BeginOnboarding(UserProfileData existingProfile = null)
        {
            _profile = existingProfile != null ? existingProfile : UserProfileStore.Load();
            if (_profile.selectedBodyAreas == null)
                _profile.selectedBodyAreas = new List<BodyArea>();
            if (_profile.customDaysPerWeek < 1 || _profile.customDaysPerWeek > 7)
                _profile.customDaysPerWeek = 3;

            if (onboardingRoot != null)
                onboardingRoot.SetActive(true);

            RefreshGenderVisuals();
            RefreshFrequencyVisuals();
            RefreshBodyAreaVisuals();

            if (cameraStatusText != null)
                cameraStatusText.text = string.Empty;

            ShowStep(0);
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

            if (genderContinueButton != null)
                genderContinueButton.onClick.AddListener(() => ShowStep(1));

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
            if (cameraStepPanel != null) cameraStepPanel.SetActive(_currentStep == 1);
            if (notificationsStepPanel != null) notificationsStepPanel.SetActive(_currentStep == 2);
            if (bodyAreasStepPanel != null) bodyAreasStepPanel.SetActive(_currentStep == 3);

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

        #endregion

        #region Step 2: Camera Permission (Mandatory)

        private void RequestCameraPermissionAndContinue()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (Permission.HasUserAuthorizedPermission(Permission.Camera))
            {
                OnCameraPermissionGranted();
                return;
            }

            var callbacks = new PermissionCallbacks();
            callbacks.PermissionGranted += _ => OnCameraPermissionGranted();
            callbacks.PermissionDenied += _ => HandleCameraDeniedFeedback();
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

            ShowStep(2);
        }

        private void HandleCameraDeniedFeedback()
        {
            _profile.cameraPermissionGranted = false;
            if (cameraStatusText != null)
                cameraStatusText.text = "Il permesso della fotocamera è obbligatorio per tracciare la postura in AR.";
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

            if (customFreqValueText != null)
            {
                int days = Mathf.Clamp(_profile.customDaysPerWeek, 1, 7);
                customFreqValueText.text = days == 1 ? "1 volta / settimana" : $"{days} volte / settimana";
            }
        }

        private void HandleNotificationsChoice(bool enable)
        {
            _profile.notificationsEnabled = enable;

#if UNITY_ANDROID && !UNITY_EDITOR
            if (enable)
            {
                const string postNotifications = "android.permission.POST_NOTIFICATIONS";
                if (!Permission.HasUserAuthorizedPermission(postNotifications))
                {
                    Permission.RequestUserPermission(postNotifications);
                }
            }
#endif

            ShowStep(3);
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
                }
            }

            if (bodyAreasSummaryText != null)
            {
                if (_profile.selectedBodyAreas.Count == 0)
                {
                    bodyAreasSummaryText.text = "Nessuna area selezionata (puoi modificare in seguito dalle Impostazioni).";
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
