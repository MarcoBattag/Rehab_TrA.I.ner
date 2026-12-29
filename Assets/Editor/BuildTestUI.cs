using System.IO;
using RehabTrainer.AR_UI;
using RehabTrainer.Core;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.Video;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.UI;
#endif

namespace RehabTrainer.Editor
{
    /// <summary>
    /// Editor utility that generates the full Portrait (1080x1920) Rehab TrA.I.ner UI Canvas
    /// in the Pokémon GO ("AR Breeze") visual theme:
    /// - Procedural HD 9-sliced Pill, Rounded Card, and Circle sprites saved under Assets/Scripts/AR_UI/Sprites/
    /// - Home, Exercise Selection, Exercise Setup (reps/sets/rest), Workout HUD (Ready + 5s Countdown,
    ///   centered title/timer, round '?' guide modal, set/rep counter, match bar, Rest overlay),
    ///   Simplified Summary, Results History, and Settings.
    /// </summary>
    public static class BuildTestUI
    {
        private const string CanvasName = "RehabTrainer_Canvas";
        private const string SpritesFolder = "Assets/Scripts/AR_UI/Sprites";

        // Pokémon GO ("AR Breeze") Palette
        private static readonly Color BgGradTop           = new Color(0.90f, 0.98f, 0.95f, 0.97f);
        private static readonly Color BgGradBottom        = new Color(0.80f, 0.93f, 0.98f, 0.97f);
        private static readonly Color ColorWhiteCard      = new Color(0.99f, 1.00f, 1.00f, 0.98f);
        private static readonly Color ColorHudLightCard   = new Color(0.98f, 1.00f, 1.00f, 0.88f);
        private static readonly Color ColorHudTopBar      = new Color(0.11f, 0.25f, 0.31f, 0.84f);
        private static readonly Color ColorModalDim       = new Color(0.05f, 0.12f, 0.16f, 0.62f);

        private static readonly Color ColorDarkText       = new Color(0.12f, 0.27f, 0.33f, 1.00f);
        private static readonly Color ColorMutedText      = new Color(0.36f, 0.50f, 0.56f, 1.00f);
        private static readonly Color ColorTealAccent     = new Color(0.11f, 0.68f, 0.59f, 1.00f);
        private static readonly Color ColorTrackBg        = new Color(0.85f, 0.91f, 0.93f, 1.00f);

        // Pill Gradients
        private static readonly Color MintStart           = new Color(0.49f, 0.91f, 0.62f, 1.00f);
        private static readonly Color MintEnd             = new Color(0.12f, 0.77f, 0.64f, 1.00f);
        private static readonly Color SkyStart            = new Color(0.35f, 0.80f, 0.94f, 1.00f);
        private static readonly Color SkyEnd              = new Color(0.14f, 0.60f, 0.85f, 1.00f);
        private static readonly Color CoralStart          = new Color(1.00f, 0.48f, 0.47f, 1.00f);
        private static readonly Color CoralEnd            = new Color(0.89f, 0.24f, 0.32f, 1.00f);
        private static readonly Color SoftPillStart       = new Color(0.92f, 0.96f, 0.98f, 1.00f);
        private static readonly Color SoftPillEnd         = new Color(0.84f, 0.91f, 0.95f, 1.00f);

        private static readonly Color ColorDropShadow     = new Color(0.06f, 0.18f, 0.22f, 0.20f);

        private static readonly ExerciseType[] SupportedExercises =
        {
            ExerciseType.AirSquat,
            ExerciseType.PushUp,
            ExerciseType.Plank,
            ExerciseType.Situps,
            ExerciseType.KettlebellSwing,
            ExerciseType.Snatch,
            ExerciseType.Affondi,
            ExerciseType.ChildPose,
            ExerciseType.GluteBridge,
            ExerciseType.KneesToChest
        };

        private struct ThemeSprites
        {
            public Sprite pill;
            public Sprite card;
            public Sprite circle;
            public Sprite star;
        }

        [MenuItem("Rehab TrA.I.ner/Reset Onboarding (First Launch)")]
        public static void ResetOnboardingPrefs()
        {
            UserProfileStore.ResetOnboarding();
            Debug.Log("[Rehab TrA.I.ner] Flag onboarding resettato: al prossimo Play partirà il flusso di primo accesso.");
        }

        [MenuItem("Rehab TrA.I.ner/Build Test UI")]
        public static void Build()
        {
            CheckTmpResources();

            GameObject existing = GameObject.Find(CanvasName);
            if (existing != null)
            {
                bool replace = EditorUtility.DisplayDialog(
                    "Rehab TrA.I.ner - Build Test UI",
                    $"Nella scena esiste già '{CanvasName}'. Vuoi sostituirlo con il nuovo tema Pokémon GO?",
                    "Sostituisci",
                    "Annulla");

                if (!replace)
                    return;

                Undo.DestroyObjectImmediate(existing);
            }

            EnsureEventSystem();
            ThemeSprites sprites = EnsureThemeSprites();

            // 1. Root Canvas + Managers
            GameObject canvasGo = new GameObject(CanvasName, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            Undo.RegisterCreatedObjectUndo(canvasGo, "Build Rehab TrA.I.ner Test UI");

            Canvas canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;

            CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080f, 1920f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0f; // Match Width so 20:9 tall phones never clip left/right edges

            WorkoutUIManager uiManager = canvasGo.AddComponent<WorkoutUIManager>();
            UIAnimationFX animationFX = canvasGo.AddComponent<UIAnimationFX>();
            MockFeedbackProvider mockProvider = canvasGo.AddComponent<MockFeedbackProvider>();

            // 2. Build all panels
            GameObject homePanel = BuildHomePanel(
                canvasGo.transform, sprites,
                out TMP_Text homeWeeklyGoalText,
                out Image homeWeeklyGoalBarFill,
                out TMP_Text homeStreakText,
                out Button homeChooseExerciseBtn,
                out Button homeResultsBtn,
                out Button homeProfileBtn,
                out Button homeSettingsBtn);

            GameObject exerciseSelectPanel = BuildExerciseSelectPanel(
                canvasGo.transform, sprites,
                out Button[] exerciseButtons,
                out Image[] exerciseButtonBgs,
                out GameObject[] exerciseStarIcons,
                out Button openCircuitSetupBtn,
                out Button openSavedCircuitsBtn,
                out Button exerciseConfirmBtn,
                out TMP_Text exerciseConfirmBtnText,
                out Button exerciseSelectBackBtn);

            GameObject exerciseSetupPanel = BuildExerciseSetupPanel(
                canvasGo.transform, sprites,
                out TMP_Text setupExerciseTitleText,
                out TMP_Text setupRepsValueText, out Button setupRepsMinusBtn, out Button setupRepsPlusBtn,
                out TMP_Text setupSetsValueText, out Button setupSetsMinusBtn, out Button setupSetsPlusBtn,
                out TMP_Text setupRestValueText, out Button setupRestMinusBtn, out Button setupRestPlusBtn,
                out Button setupStartBtn, out Button setupBackBtn);

            GameObject circuitStepPanel = BuildCircuitStepPanel(
                canvasGo.transform, sprites,
                out TMP_Text circuitStepTitleText,
                out TMP_Text circuitAddedListText,
                out Button[] circuitChipBtns, out Image[] circuitChipBgs, out TMP_Text[] circuitChipLbls,
                out TMP_Text circuitStepRepsValText, out Button circuitStepRepsMinusBtn, out Button circuitStepRepsPlusBtn,
                out Button circuitNextExerciseBtn, out Button circuitFinishComposeBtn, out Button circuitStepBackBtn);

            GameObject circuitConfigPanel = BuildCircuitConfigPanel(
                canvasGo.transform, sprites,
                out TMP_Text circuitConfigSummaryText,
                out TMP_Text circuitRoundsValText, out Button circuitRoundsMinusBtn, out Button circuitRoundsPlusBtn,
                out TMP_Text circuitExRestValText, out Button circuitExRestMinusBtn, out Button circuitExRestPlusBtn,
                out TMP_Text circuitRoundRestValText, out Button circuitRoundRestMinusBtn, out Button circuitRoundRestPlusBtn,
                out Button openSaveCircuitModalBtn, out TMP_Text circuitSaveFeedbackText,
                out GameObject saveCircuitModal, out TMP_InputField saveCircuitNameInput, out Button saveCircuitConfirmBtn, out Button saveCircuitCancelBtn,
                out Button circuitStartBtn, out Button circuitConfigBackBtn);

            GameObject savedCircuitsPanel = BuildSavedCircuitsPanel(
                canvasGo.transform, sprites,
                out Transform savedCircuitsListContainer,
                out GameObject savedCircuitCardTemplate,
                out GameObject savedCircuitsEmptyState,
                out Button savedCircuitsBackBtn);

            GameObject profilePanel = BuildProfilePanel(
                canvasGo.transform, sprites,
                out TMP_Text profileGenderText,
                out TMP_Text profileGoalText,
                out TMP_Text profileAreasText,
                out TMP_Text profileLastPainText,
                out Button profileEditBtn,
                out Button profileBackBtn);

            GameObject resultsPanel = BuildResultsPanel(
                canvasGo.transform, sprites,
                out TMP_Text resultsTotalSessionsText,
                out TMP_Text resultsTotalRepsText,
                out TMP_Text resultsGlobalAvgMatchText,
                out Button resultsAllFilterBtn, out Image resultsAllFilterBg, out TMP_Text resultsAllFilterLbl,
                out TMP_Dropdown resultsExerciseDropdown,
                out Transform resultsListContainer,
                out GameObject resultDateHeaderTemplate,
                out GameObject resultCardTemplate,
                out GameObject resultsEmptyState,
                out Button resultsBackBtn);

            GameObject settingsPanel = BuildSettingsPanel(
                canvasGo.transform, sprites,
                out Toggle showCorrectionBannerToggle,
                out Toggle audioFeedbackToggle,
                out Toggle showGhostAvatarToggle,
                out Toggle showSkeletonToggle,
                out Toggle useFrontCameraToggle,
                out Slider ghostSpeedSlider,
                out TMP_Text ghostSpeedValueText,
                out Slider greenThresholdSlider,
                out TMP_Text greenThresholdValueText,
                out TMP_Text reminderFreqValueText,
                out Button reminderFreqMinusBtn,
                out Button reminderFreqPlusBtn,
                out Button settingsBackBtn);

            GameObject workoutPanel = BuildWorkoutPanel(
                canvasGo.transform, sprites,
                out TMP_Text exerciseTitleText,
                out TMP_Text timerText,
                out Button helpButton,
                out ExerciseGuideModal guideModal,
                out Image repCardBackground,
                out TMP_Text setCounterText,
                out TMP_Text repCountText,
                out Image matchBarFill,
                out TMP_Text matchPercentText,
                out GameObject correctionBanner,
                out Image correctionBannerBg,
                out TMP_Text correctionMessageText,
                out Button endWorkoutButton,
                out Button rotateAvatarButton,
                out GameObject readyOverlay,
                out Button startCountdownBtn,
                out TMP_Text readySummaryText,
                out GameObject countdownOverlay,
                out TMP_Text countdownNumberText,
                out TMP_Text countdownLabelText,
                out GameObject restOverlay,
                out TMP_Text restTimerText,
                out TMP_Text restNextSetText,
                out Button skipRestBtn);

            GameObject summaryPanel = BuildSummaryPanel(
                canvasGo.transform, sprites,
                out TMP_Text summaryExerciseText,
                out TMP_Text summaryRepsText,
                out TMP_Text summaryDurationText,
                out TMP_Text summaryAvgMatchText,
                out TMP_Text summaryErrorsText,
                out Slider summaryPainSlider,
                out TMP_Text summaryPainValueText,
                out Button retryButton,
                out Button backToMenuButton);

            OnboardingManager onboardingManager = BuildOnboardingPanel(canvasGo.transform, sprites);

            // Initial editor visibility: Home active, others inactive
            homePanel.SetActive(true);
            exerciseSelectPanel.SetActive(false);
            exerciseSetupPanel.SetActive(false);
            circuitStepPanel.SetActive(false);
            circuitConfigPanel.SetActive(false);
            savedCircuitsPanel.SetActive(false);
            profilePanel.SetActive(false);
            resultsPanel.SetActive(false);
            settingsPanel.SetActive(false);
            workoutPanel.SetActive(false);
            summaryPanel.SetActive(false);
            onboardingManager.gameObject.SetActive(false);

            // 3. Wire all Inspector references
            AssignManagerReferences(
                uiManager, onboardingManager, animationFX,
                homePanel, exerciseSelectPanel, exerciseSetupPanel, circuitStepPanel, circuitConfigPanel, savedCircuitsPanel, profilePanel,
                resultsPanel, settingsPanel, workoutPanel, summaryPanel,
                homeWeeklyGoalText, homeWeeklyGoalBarFill, homeStreakText,
                homeChooseExerciseBtn, homeResultsBtn, homeProfileBtn, homeSettingsBtn,
                exerciseButtons, exerciseButtonBgs, exerciseStarIcons, openCircuitSetupBtn, openSavedCircuitsBtn,
                exerciseConfirmBtn, exerciseConfirmBtnText, exerciseSelectBackBtn,
                setupExerciseTitleText,
                setupRepsValueText, setupRepsMinusBtn, setupRepsPlusBtn,
                setupSetsValueText, setupSetsMinusBtn, setupSetsPlusBtn,
                setupRestValueText, setupRestMinusBtn, setupRestPlusBtn,
                setupStartBtn, setupBackBtn,
                circuitStepTitleText, circuitAddedListText,
                circuitChipBtns, circuitChipBgs, circuitChipLbls,
                circuitStepRepsValText, circuitStepRepsMinusBtn, circuitStepRepsPlusBtn,
                circuitNextExerciseBtn, circuitFinishComposeBtn, circuitStepBackBtn,
                circuitConfigSummaryText,
                circuitRoundsValText, circuitRoundsMinusBtn, circuitRoundsPlusBtn,
                circuitExRestValText, circuitExRestMinusBtn, circuitExRestPlusBtn,
                circuitRoundRestValText, circuitRoundRestMinusBtn, circuitRoundRestPlusBtn,
                openSaveCircuitModalBtn, circuitSaveFeedbackText,
                saveCircuitModal, saveCircuitNameInput, saveCircuitConfirmBtn, saveCircuitCancelBtn,
                circuitStartBtn, circuitConfigBackBtn,
                savedCircuitsListContainer, savedCircuitCardTemplate, savedCircuitsEmptyState, savedCircuitsBackBtn,
                profileGenderText, profileGoalText, profileAreasText, profileLastPainText, profileEditBtn, profileBackBtn,
                exerciseTitleText, timerText, helpButton, guideModal, repCardBackground, setCounterText, repCountText, matchBarFill, matchPercentText,
                correctionBanner, correctionBannerBg, correctionMessageText, endWorkoutButton, rotateAvatarButton,
                readyOverlay, startCountdownBtn, readySummaryText,
                countdownOverlay, countdownNumberText, countdownLabelText,
                restOverlay, restTimerText, restNextSetText, skipRestBtn,
                summaryExerciseText, summaryRepsText, summaryDurationText, summaryAvgMatchText, summaryErrorsText,
                summaryPainSlider, summaryPainValueText, retryButton, backToMenuButton,
                resultsTotalSessionsText, resultsTotalRepsText, resultsGlobalAvgMatchText,
                resultsAllFilterBtn, resultsAllFilterBg, resultsAllFilterLbl, resultsExerciseDropdown,
                resultsListContainer, resultDateHeaderTemplate, resultCardTemplate, resultsEmptyState, resultsBackBtn,
                showCorrectionBannerToggle, audioFeedbackToggle, showGhostAvatarToggle,
                showSkeletonToggle, useFrontCameraToggle, ghostSpeedSlider, ghostSpeedValueText,
                greenThresholdSlider, greenThresholdValueText,
                reminderFreqValueText, reminderFreqMinusBtn, reminderFreqPlusBtn, settingsBackBtn);

            AssignMockProviderReferences(mockProvider, uiManager);

            EditorUtility.SetDirty(canvasGo);
            EditorSceneManager.MarkSceneDirty(canvasGo.scene);
            Selection.activeGameObject = canvasGo;

            Debug.Log("[Rehab TrA.I.ner] Test UI in stile Pokémon GO generata! Inclusi Setup Serie/Reps/Riposo, pulsante Inizia (5s) e Timer Riposo.");
        }

        #region Home Panel

        private static GameObject BuildHomePanel(
            Transform parent,
            ThemeSprites sprites,
            out TMP_Text weeklyGoalText,
            out Image weeklyGoalBarFill,
            out TMP_Text streakText,
            out Button chooseExerciseBtn,
            out Button resultsBtn,
            out Button profileBtn,
            out Button settingsBtn)
        {
            GameObject panel = CreateGradientBackdropPanel("HomePanel", parent);

            GameObject heroCard = CreateCard("HomeCard", panel.transform, sprites.card, ColorWhiteCard, new Vector2(920f, 1460f));
            RectTransform heroRt = heroCard.GetComponent<RectTransform>();
            heroRt.anchorMin = new Vector2(0.5f, 0.5f);
            heroRt.anchorMax = new Vector2(0.5f, 0.5f);
            heroRt.pivot = new Vector2(0.5f, 0.5f);
            heroRt.anchoredPosition = Vector2.zero;

            // Circular Mint Emblem
            GameObject emblem = CreateUIObject("BrandBadge", heroCard.transform);
            SetTopCenterRect(emblem.GetComponent<RectTransform>(), -55f, 130f, 130f);
            Image emblemImg = emblem.AddComponent<Image>();
            emblemImg.sprite = sprites.circle;
            emblemImg.color = Color.white;
            emblem.AddComponent<UIGradient>().SetColors(MintStart, MintEnd, UIGradient.Direction.Diagonal);
            AddSoftShadow(emblem);
            TMP_Text emblemTxt = CreateTMPText("BadgeIcon", emblem.transform, "AR", 48, FontStyles.Bold, Color.white, TextAlignmentOptions.Center);
            StretchWithPadding(emblemTxt.rectTransform, 0f, 0f);

            TMP_Text title = CreateTMPText("AppTitleText", heroCard.transform, "Rehab TrA.I.ner", 62, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            SetTopCenterRect(title.rectTransform, -205f, 840f, 82f);

            TMP_Text subtitle = CreateTMPText("AppSubtitleText", heroCard.transform, "Il tuo personal trainer AR per la riabilitazione", 28, FontStyles.Normal, ColorMutedText, TextAlignmentOptions.Center);
            SetTopCenterRect(subtitle.rectTransform, -290f, 820f, 48f);

            // Weekly Goal & Streak Progress Card
            GameObject goalCard = CreateCard("WeeklyGoalCard", heroCard.transform, sprites.card, new Color(0.93f, 0.98f, 0.96f, 1f), new Vector2(780f, 190f), addShadow: false);
            SetTopCenterRect(goalCard.GetComponent<RectTransform>(), -365f, 780f, 190f);

            weeklyGoalText = CreateTMPText("WeeklyGoalText", goalCard.transform, "Obiettivo Settimanale: 0 / 3 sessioni", 30, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            SetTopCenterRect(weeklyGoalText.rectTransform, -24f, 720f, 46f);

            GameObject goalTrack = CreateUIObject("GoalTrack", goalCard.transform);
            SetTopCenterRect(goalTrack.GetComponent<RectTransform>(), -88f, 680f, 26f);
            Image gtImg = goalTrack.AddComponent<Image>();
            ConfigureRoundPillImage(gtImg, sprites.pill, 26f);
            gtImg.color = ColorTrackBg;
            goalTrack.AddComponent<RectMask2D>();

            GameObject goalFillGo = CreateUIObject("GoalFill", goalTrack.transform);
            StretchWithPadding(goalFillGo.GetComponent<RectTransform>(), 0f, 0f);
            weeklyGoalBarFill = goalFillGo.AddComponent<Image>();
            ConfigureRoundPillImage(weeklyGoalBarFill, sprites.pill, 26f);
            weeklyGoalBarFill.color = MintEnd;

            streakText = CreateTMPText("StreakText", goalCard.transform, "Costanza: 0 giorni di fila", 26, FontStyles.Bold, ColorTealAccent, TextAlignmentOptions.Center);
            RectTransform stRt = streakText.rectTransform;
            stRt.anchorMin = new Vector2(0.5f, 0f); stRt.anchorMax = new Vector2(0.5f, 0f); stRt.pivot = new Vector2(0.5f, 0f);
            stRt.anchoredPosition = new Vector2(0f, 22f);
            stRt.sizeDelta = new Vector2(720f, 42f);

            // Compact Centered Pill Buttons
            GameObject btnGroup = CreateUIObject("HomeButtons", heroCard.transform);
            RectTransform groupRt = btnGroup.GetComponent<RectTransform>();
            groupRt.anchorMin = new Vector2(0.5f, 0f);
            groupRt.anchorMax = new Vector2(0.5f, 0f);
            groupRt.pivot = new Vector2(0.5f, 0f);
            groupRt.anchoredPosition = new Vector2(0f, 72f);
            groupRt.sizeDelta = new Vector2(540f, 610f);

            VerticalLayoutGroup vlg = btnGroup.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 26f;
            vlg.childAlignment = TextAnchor.MiddleCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            chooseExerciseBtn = CreatePillButton("Btn_ScegliEsercizio", btnGroup.transform, "Scegli Esercizio", 38, MintStart, MintEnd, Color.white, sprites.pill, new Vector2(540f, 126f));
            resultsBtn        = CreatePillButton("Btn_Risultati",       btnGroup.transform, "Risultati",        38, SkyStart, SkyEnd, Color.white, sprites.pill, new Vector2(540f, 126f));
            profileBtn        = CreatePillButton("Btn_Profilo",         btnGroup.transform, "Profilo",          38, new Color(0.84f, 0.96f, 0.93f, 1f), new Color(0.74f, 0.92f, 0.89f, 1f), ColorDarkText, sprites.pill, new Vector2(540f, 126f));
            settingsBtn       = CreatePillButton("Btn_Impostazioni",    btnGroup.transform, "Impostazioni",     38, SoftPillStart, SoftPillEnd, ColorDarkText, sprites.pill, new Vector2(540f, 126f));

            return panel;
        }

        #endregion

        #region Exercise Select Panel

        private static GameObject BuildExerciseSelectPanel(
            Transform parent,
            ThemeSprites sprites,
            out Button[] exerciseButtons,
            out Image[] exerciseButtonBgs,
            out GameObject[] exerciseStarIcons,
            out Button openCircuitSetupBtn,
            out Button openSavedCircuitsBtn,
            out Button confirmExerciseBtn,
            out TMP_Text confirmExerciseBtnText,
            out Button backButton)
        {
            GameObject panel = CreateGradientBackdropPanel("ExerciseSelectPanel", parent);
            BuildSubScreenHeader(panel.transform, sprites, "Scegli Esercizio", out backButton);

            // Scrollable middle section (Circuits on top, then all 6 exercises below)
            GameObject scrollGo = CreateUIObject("ExerciseSelectScrollView", panel.transform);
            RectTransform scrollRt = scrollGo.GetComponent<RectTransform>();
            scrollRt.anchorMin = Vector2.zero;
            scrollRt.anchorMax = Vector2.one;
            scrollRt.offsetMin = new Vector2(0f, 210f);  // Leave room for fixed bottom Confirm bar
            scrollRt.offsetMax = new Vector2(0f, -195f); // Below header

            ScrollRect scrollRect = scrollGo.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Elastic;
            scrollRect.scrollSensitivity = 35f;

            GameObject viewport = CreateUIObject("Viewport", scrollGo.transform);
            StretchWithPadding(viewport.GetComponent<RectTransform>(), 0f, 0f);
            viewport.AddComponent<RectMask2D>();
            scrollRect.viewport = viewport.GetComponent<RectTransform>();

            GameObject contentGo = CreateUIObject("Content", viewport.transform);
            RectTransform contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.anchoredPosition = Vector2.zero;
            contentRt.sizeDelta = Vector2.zero;

            VerticalLayoutGroup vlg = contentGo.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(0, 0, 32, 36);
            vlg.spacing = 24f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = false;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = false;
            vlg.childForceExpandHeight = false;

            ContentSizeFitter csf = contentGo.AddComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scrollRect.content = contentRt;

            // 1. Top Circuit Buttons: "Crea Circuito" & "Scegli Circuito"
            openCircuitSetupBtn = CreatePillButton("Btn_CreaCircuito", contentGo.transform, "Crea Circuito", 36, SkyStart, SkyEnd, Color.white, sprites.pill, new Vector2(540f, 118f));
            openSavedCircuitsBtn = CreatePillButton("Btn_ScegliCircuito", contentGo.transform, "Scegli Circuito", 36, new Color(0.84f, 0.96f, 0.93f, 1f), new Color(0.74f, 0.92f, 0.89f, 1f), ColorDarkText, sprites.pill, new Vector2(540f, 118f));

            // Section Divider
            TMP_Text divTxt = CreateTMPText("DividerLabel", contentGo.transform, "Esercizi Singoli", 28, FontStyles.Bold, ColorMutedText, TextAlignmentOptions.Center);
            divTxt.rectTransform.sizeDelta = new Vector2(540f, 44f);

            // 2. All 6 Exercise Buttons below
            exerciseButtons = new Button[SupportedExercises.Length];
            exerciseButtonBgs = new Image[SupportedExercises.Length];
            exerciseStarIcons = new GameObject[SupportedExercises.Length];
            for (int i = 0; i < SupportedExercises.Length; i++)
            {
                ExerciseType ex = SupportedExercises[i];
                string displayName = WorkoutUIManager.GetExerciseDisplayName(ex);
                Button btn = CreatePillButton($"Btn_{ex}", contentGo.transform, displayName, 34, ColorWhiteCard, new Color(0.95f, 0.99f, 0.98f, 1f), ColorDarkText, sprites.pill, new Vector2(540f, 134f));
                exerciseButtons[i] = btn;
                exerciseButtonBgs[i] = btn.GetComponent<Image>();

                GameObject starGo = CreateUIObject("RecommendedStar", btn.transform);
                RectTransform starRt = starGo.GetComponent<RectTransform>();
                starRt.anchorMin = new Vector2(0f, 0.5f);
                starRt.anchorMax = new Vector2(0f, 0.5f);
                starRt.pivot = new Vector2(0f, 0.5f);
                starRt.anchoredPosition = new Vector2(36f, 0f);
                starRt.sizeDelta = new Vector2(46f, 46f);

                Image starImg = starGo.AddComponent<Image>();
                starImg.sprite = sprites.star;
                starImg.color = ColorTealAccent;
                starImg.raycastTarget = false;
                starGo.SetActive(false);

                exerciseStarIcons[i] = starGo;
            }

            // 3. Fixed Bottom Footer (always visible regardless of scroll!)
            GameObject footer = CreateUIObject("BottomConfirmBar", panel.transform);
            RectTransform fRt = footer.GetComponent<RectTransform>();
            fRt.anchorMin = new Vector2(0f, 0f);
            fRt.anchorMax = new Vector2(1f, 0f);
            fRt.pivot = new Vector2(0.5f, 0f);
            fRt.anchoredPosition = Vector2.zero;
            fRt.sizeDelta = new Vector2(0f, 205f);

            Image fBg = footer.AddComponent<Image>();
            fBg.color = new Color(0.98f, 1.00f, 0.99f, 0.96f);
            AddSoftShadow(footer);

            confirmExerciseBtn = CreatePillButton("Btn_ConfirmExercise", footer.transform, "Seleziona un esercizio", 36, MintStart, MintEnd, Color.white, sprites.pill, new Vector2(540f, 126f));
            RectTransform cRt = confirmExerciseBtn.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0.5f, 0.5f);
            cRt.anchorMax = new Vector2(0.5f, 0.5f);
            cRt.pivot = new Vector2(0.5f, 0.5f);
            cRt.anchoredPosition = Vector2.zero;
            confirmExerciseBtnText = confirmExerciseBtn.GetComponentInChildren<TMP_Text>();

            return panel;
        }

        #endregion

        #region Circuit 2-Step Panels & Profile Panel

        private static GameObject BuildCircuitStepPanel(
            Transform parent,
            ThemeSprites sprites,
            out TMP_Text stepTitleText,
            out TMP_Text addedListText,
            out Button[] chipButtons,
            out Image[] chipBgs,
            out TMP_Text[] chipLabels,
            out TMP_Text repsValText, out Button repsMinusBtn, out Button repsPlusBtn,
            out Button nextExerciseBtn, out Button finishComposeBtn, out Button backButton)
        {
            GameObject panel = CreateGradientBackdropPanel("CircuitStepPanel", parent);
            BuildSubScreenHeader(panel.transform, sprites, "Crea Circuito", out backButton);

            GameObject card = CreateCard("CircuitStepCard", panel.transform, sprites.card, ColorWhiteCard, new Vector2(920f, 1380f));
            RectTransform cardRt = card.GetComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f); cardRt.anchorMax = new Vector2(0.5f, 0.5f); cardRt.pivot = new Vector2(0.5f, 0.5f);
            cardRt.anchoredPosition = new Vector2(0f, -45f);

            stepTitleText = CreateTMPText("CircuitStepTitle", card.transform, "Esercizio #1", 48, FontStyles.Bold, ColorTealAccent, TextAlignmentOptions.Center);
            SetTopCenterRect(stepTitleText.rectTransform, -46f, 820f, 66f);

            addedListText = CreateTMPText("CircuitAddedList", card.transform, "Scegli il 1° esercizio e le sue ripetizioni.", 28, FontStyles.Normal, ColorMutedText, TextAlignmentOptions.Center);
            addedListText.textWrappingMode = TextWrappingModes.Normal;
            SetTopCenterRect(addedListText.rectTransform, -122f, 820f, 82f);

            GameObject scrollGo = CreateUIObject("CircuitChipsScrollView", card.transform);
            SetTopCenterRect(scrollGo.GetComponent<RectTransform>(), -198f, 840f, 456f);
            ScrollRect chipsSr = scrollGo.AddComponent<ScrollRect>();
            chipsSr.horizontal = false;
            chipsSr.vertical = true;
            chipsSr.movementType = ScrollRect.MovementType.Elastic;
            chipsSr.scrollSensitivity = 35f;

            GameObject chipsViewport = CreateUIObject("Viewport", scrollGo.transform);
            StretchWithPadding(chipsViewport.GetComponent<RectTransform>(), 0f, 0f);
            chipsViewport.AddComponent<RectMask2D>();
            chipsSr.viewport = chipsViewport.GetComponent<RectTransform>();

            GameObject gridGo = CreateUIObject("CircuitChipsGrid", chipsViewport.transform);
            RectTransform gridRt = gridGo.GetComponent<RectTransform>();
            gridRt.anchorMin = new Vector2(0f, 1f);
            gridRt.anchorMax = new Vector2(1f, 1f);
            gridRt.pivot = new Vector2(0.5f, 1f);
            gridRt.anchoredPosition = Vector2.zero;
            gridRt.sizeDelta = Vector2.zero;

            GridLayoutGroup gl = gridGo.AddComponent<GridLayoutGroup>();
            gl.cellSize = new Vector2(395f, 76f);
            gl.spacing = new Vector2(24f, 14f);
            gl.padding = new RectOffset(0, 0, 4, 8);
            gl.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            gl.constraintCount = 2;
            gl.childAlignment = TextAnchor.UpperCenter;

            ContentSizeFitter gridCsf = gridGo.AddComponent<ContentSizeFitter>();
            gridCsf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            gridCsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            chipsSr.content = gridRt;

            chipButtons = new Button[SupportedExercises.Length];
            chipBgs = new Image[SupportedExercises.Length];
            chipLabels = new TMP_Text[SupportedExercises.Length];

            for (int i = 0; i < SupportedExercises.Length; i++)
            {
                string label = WorkoutUIManager.GetExerciseDisplayName(SupportedExercises[i]);
                Button btn = CreateFlatPillButton($"CircuitChip_{SupportedExercises[i]}", gridGo.transform, label, 28, new Color(0.91f, 0.95f, 0.97f, 1f), ColorDarkText, sprites.pill, new Vector2(395f, 76f));
                chipButtons[i] = btn;
                chipBgs[i] = btn.GetComponent<Image>();
                chipLabels[i] = btn.GetComponentInChildren<TMP_Text>();
            }

            // Per-exercise Reps Stepper
            GameObject stepperHolder = CreateUIObject("StepRepsHolder", card.transform);
            SetTopCenterRect(stepperHolder.GetComponent<RectTransform>(), -682f, 800f, 175f);
            CreateStepperRow("CircuitStep_RepsRow", stepperHolder.transform, "Ripetizioni per questo esercizio", "10", sprites, out repsMinusBtn, out repsValText, out repsPlusBtn);

            // Two stacked uniform 540px action buttons: "Prossimo Esercizio" + "Fine Circuito"
            GameObject btnsGo = CreateUIObject("CircuitStepButtons", card.transform);
            RectTransform btnsRt = btnsGo.GetComponent<RectTransform>();
            btnsRt.anchorMin = new Vector2(0.5f, 0f); btnsRt.anchorMax = new Vector2(0.5f, 0f); btnsRt.pivot = new Vector2(0.5f, 0f);
            btnsRt.anchoredPosition = new Vector2(0f, 65f);
            btnsRt.sizeDelta = new Vector2(540f, 280f);

            VerticalLayoutGroup bvlg = btnsGo.AddComponent<VerticalLayoutGroup>();
            bvlg.spacing = 26f;
            bvlg.childAlignment = TextAnchor.MiddleCenter;
            bvlg.childControlWidth = true;
            bvlg.childControlHeight = false;

            nextExerciseBtn  = CreatePillButton("Btn_ProssimoEsercizio", btnsGo.transform, "Prossimo Esercizio", 36, SkyStart, SkyEnd, Color.white, sprites.pill, new Vector2(540f, 124f));
            finishComposeBtn = CreatePillButton("Btn_FineCircuito",      btnsGo.transform, "Fine Circuito",      36, MintStart, MintEnd, Color.white, sprites.pill, new Vector2(540f, 124f));

            return panel;
        }

        private static GameObject BuildCircuitConfigPanel(
            Transform parent,
            ThemeSprites sprites,
            out TMP_Text configSummaryText,
            out TMP_Text roundsValText, out Button roundsMinusBtn, out Button roundsPlusBtn,
            out TMP_Text exRestValText, out Button exRestMinusBtn, out Button exRestPlusBtn,
            out TMP_Text roundRestValText, out Button roundRestMinusBtn, out Button roundRestPlusBtn,
            out Button openSaveModalBtn, out TMP_Text saveFeedbackText,
            out GameObject saveModal, out TMP_InputField saveNameInput, out Button saveConfirmBtn, out Button saveCancelBtn,
            out Button startCircuitBtn, out Button backButton)
        {
            GameObject panel = CreateGradientBackdropPanel("CircuitConfigPanel", parent);
            BuildSubScreenHeader(panel.transform, sprites, "Imposta Circuito", out backButton);

            GameObject card = CreateCard("CircuitConfigCard", panel.transform, sprites.card, ColorWhiteCard, new Vector2(920f, 1480f));
            RectTransform cardRt = card.GetComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f); cardRt.anchorMax = new Vector2(0.5f, 0.5f); cardRt.pivot = new Vector2(0.5f, 0.5f);
            cardRt.anchoredPosition = new Vector2(0f, -65f);

            configSummaryText = CreateTMPText("CircuitConfigSummary", card.transform, "Circuito: Air Squat ×10 → Push Up ×12", 28, FontStyles.Bold, ColorTealAccent, TextAlignmentOptions.Center);
            configSummaryText.textWrappingMode = TextWrappingModes.Normal;
            SetTopCenterRect(configSummaryText.rectTransform, -42f, 820f, 96f);

            GameObject rowsGo = CreateUIObject("CircuitConfigRows", card.transform);
            SetTopCenterRect(rowsGo.GetComponent<RectTransform>(), -160f, 800f, 580f);
            VerticalLayoutGroup vlg = rowsGo.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 28f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;

            CreateStepperRow("Cfg_Rounds",    rowsGo.transform, "Numero di serie del circuito", "3",   sprites, out roundsMinusBtn,    out roundsValText,    out roundsPlusBtn);
            CreateStepperRow("Cfg_ExRest",    rowsGo.transform, "Riposo tra gli esercizi",      "20s", sprites, out exRestMinusBtn,    out exRestValText,    out exRestPlusBtn);
            CreateStepperRow("Cfg_RoundRest", rowsGo.transform, "Riposo tra le serie",          "60s", sprites, out roundRestMinusBtn, out roundRestValText, out roundRestPlusBtn);

            saveFeedbackText = CreateTMPText("CircuitSaveFeedbackText", card.transform, string.Empty, 28, FontStyles.Bold, ColorTealAccent, TextAlignmentOptions.Center);
            RectTransform fbRt = saveFeedbackText.rectTransform;
            fbRt.anchorMin = new Vector2(0.5f, 0f); fbRt.anchorMax = new Vector2(0.5f, 0f); fbRt.pivot = new Vector2(0.5f, 0f);
            fbRt.anchoredPosition = new Vector2(0f, 340f);
            fbRt.sizeDelta = new Vector2(760f, 44f);

            // Stacked 540px action buttons: "Salva Circuito" above "Avvia Circuito"
            GameObject actionBtns = CreateUIObject("CircuitConfigButtons", card.transform);
            RectTransform abRt = actionBtns.GetComponent<RectTransform>();
            abRt.anchorMin = new Vector2(0.5f, 0f); abRt.anchorMax = new Vector2(0.5f, 0f); abRt.pivot = new Vector2(0.5f, 0f);
            abRt.anchoredPosition = new Vector2(0f, 54f);
            abRt.sizeDelta = new Vector2(540f, 270f);

            VerticalLayoutGroup abVlg = actionBtns.AddComponent<VerticalLayoutGroup>();
            abVlg.spacing = 24f;
            abVlg.childAlignment = TextAnchor.MiddleCenter;
            abVlg.childControlWidth = true;
            abVlg.childControlHeight = false;

            openSaveModalBtn = CreatePillButton("SaveCircuitButton",  actionBtns.transform, "Salva Circuito", 36, SkyStart, SkyEnd, Color.white, sprites.pill, new Vector2(540f, 118f));
            startCircuitBtn  = CreatePillButton("StartCircuitButton", actionBtns.transform, "Avvia Circuito", 38, MintStart, MintEnd, Color.white, sprites.pill, new Vector2(540f, 124f));

            // --- Save Circuit Name Modal ---
            saveModal = CreateFullStretchPanel("SaveCircuitModal", panel.transform, ColorModalDim);
            GameObject modalCard = CreateCard("SaveModalCard", saveModal.transform, sprites.card, ColorWhiteCard, new Vector2(840f, 560f));
            RectTransform mcRt = modalCard.GetComponent<RectTransform>();
            mcRt.anchorMin = new Vector2(0.5f, 0.5f); mcRt.anchorMax = new Vector2(0.5f, 0.5f); mcRt.pivot = new Vector2(0.5f, 0.5f);
            mcRt.anchoredPosition = Vector2.zero;

            TMP_Text mTitle = CreateTMPText("ModalTitle", modalCard.transform, "Salva Circuito", 44, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            SetTopCenterRect(mTitle.rectTransform, -48f, 740f, 64f);

            TMP_Text mHint = CreateTMPText("ModalHint", modalCard.transform, "Inserisci un nome per ritrovarlo in 'Scegli Circuito'", 28, FontStyles.Normal, ColorMutedText, TextAlignmentOptions.Center);
            SetTopCenterRect(mHint.rectTransform, -124f, 740f, 48f);

            saveNameInput = CreateRoundedInputField("CircuitNameInput", modalCard.transform, "Es. Riabilitazione Ginocchio", sprites, new Vector2(720f, 102f));
            SetTopCenterRect(saveNameInput.GetComponent<RectTransform>(), -210f, 720f, 102f);

            GameObject mBtns = CreateUIObject("ModalButtons", modalCard.transform);
            RectTransform mbRt = mBtns.GetComponent<RectTransform>();
            mbRt.anchorMin = new Vector2(0.5f, 0f); mbRt.anchorMax = new Vector2(0.5f, 0f); mbRt.pivot = new Vector2(0.5f, 0f);
            mbRt.anchoredPosition = new Vector2(0f, 60f);
            mbRt.sizeDelta = new Vector2(720f, 114f);

            HorizontalLayoutGroup mHlg = mBtns.AddComponent<HorizontalLayoutGroup>();
            mHlg.spacing = 28f;
            mHlg.childAlignment = TextAnchor.MiddleCenter;
            mHlg.childControlWidth = true;
            mHlg.childControlHeight = true;
            mHlg.childForceExpandWidth = true;

            saveCancelBtn  = CreatePillButton("CancelSaveBtn",  mBtns.transform, "Annulla", 34, SoftPillStart, SoftPillEnd, ColorDarkText, sprites.pill, new Vector2(340f, 112f));
            saveConfirmBtn = CreatePillButton("ConfirmSaveBtn", mBtns.transform, "Salva",   36, MintStart, MintEnd, Color.white, sprites.pill, new Vector2(340f, 112f));

            saveModal.SetActive(false);
            return panel;
        }

        private static GameObject BuildSavedCircuitsPanel(
            Transform parent,
            ThemeSprites sprites,
            out Transform listContainer,
            out GameObject cardTemplate,
            out GameObject emptyState,
            out Button backButton)
        {
            GameObject panel = CreateGradientBackdropPanel("SavedCircuitsPanel", parent);
            BuildSubScreenHeader(panel.transform, sprites, "Scegli Circuito", out backButton);

            emptyState = CreateUIObject("SavedCircuitsEmptyState", panel.transform);
            RectTransform eRt = emptyState.GetComponent<RectTransform>();
            eRt.anchorMin = new Vector2(0.5f, 0.5f); eRt.anchorMax = new Vector2(0.5f, 0.5f); eRt.pivot = new Vector2(0.5f, 0.5f);
            eRt.anchoredPosition = Vector2.zero;
            eRt.sizeDelta = new Vector2(840f, 220f);

            TMP_Text eTxt = CreateTMPText("EmptyText", emptyState.transform,
                "Nessun circuito salvato.\nCreane uno da 'Crea Circuito' e premi 'Salva Circuito'!",
                32, FontStyles.Normal, ColorMutedText, TextAlignmentOptions.Center);
            eTxt.textWrappingMode = TextWrappingModes.Normal;
            StretchWithPadding(eTxt.rectTransform, 10f, 10f);

            GameObject scrollGo = CreateUIObject("SavedCircuitsScrollView", panel.transform);
            RectTransform scrollRt = scrollGo.GetComponent<RectTransform>();
            scrollRt.anchorMin = Vector2.zero;
            scrollRt.anchorMax = Vector2.one;
            scrollRt.offsetMin = new Vector2(50f, 60f);
            scrollRt.offsetMax = new Vector2(-50f, -225f);

            ScrollRect sr = scrollGo.AddComponent<ScrollRect>();
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Elastic;
            sr.scrollSensitivity = 35f;

            GameObject viewport = CreateUIObject("Viewport", scrollGo.transform);
            StretchWithPadding(viewport.GetComponent<RectTransform>(), 0f, 0f);
            viewport.AddComponent<RectMask2D>();
            sr.viewport = viewport.GetComponent<RectTransform>();

            GameObject content = CreateUIObject("Content", viewport.transform);
            RectTransform cRt = content.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0f, 1f); cRt.anchorMax = new Vector2(1f, 1f); cRt.pivot = new Vector2(0.5f, 1f);
            cRt.anchoredPosition = Vector2.zero;
            cRt.sizeDelta = Vector2.zero;

            VerticalLayoutGroup vlg = content.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 26f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;

            ContentSizeFitter csf = content.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            sr.content = cRt;
            listContainer = content.transform;

            // Template Card (no Shadow inside ScrollView for smooth 60fps scrolling on mobile)
            cardTemplate = CreateCard("SavedCircuitCardTemplate", content.transform, sprites.card, ColorWhiteCard, new Vector2(960f, 310f), addShadow: false);

            GameObject hRow = CreateUIObject("HeaderRow", cardTemplate.transform);
            RectTransform hrRt = hRow.GetComponent<RectTransform>();
            hrRt.anchorMin = new Vector2(0f, 1f); hrRt.anchorMax = new Vector2(1f, 1f); hrRt.pivot = new Vector2(0.5f, 1f);
            hrRt.anchoredPosition = new Vector2(0f, -24f);
            hrRt.sizeDelta = new Vector2(-64f, 54f);

            TMP_Text nameTxt = CreateTMPText("CircuitNameText", hRow.transform, "Circuito 1", 38, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Left);
            StretchWithPadding(nameTxt.rectTransform, 0f, 0f);

            TMP_Text seqTxt = CreateTMPText("CircuitSequenceText", cardTemplate.transform, "Air Squat ×10 → Push Up ×12", 28, FontStyles.Bold, ColorTealAccent, TextAlignmentOptions.Left);
            seqTxt.textWrappingMode = TextWrappingModes.Normal;
            RectTransform sqRt = seqTxt.rectTransform;
            sqRt.anchorMin = new Vector2(0f, 1f); sqRt.anchorMax = new Vector2(1f, 1f); sqRt.pivot = new Vector2(0.5f, 1f);
            sqRt.anchoredPosition = new Vector2(0f, -86f);
            sqRt.sizeDelta = new Vector2(-64f, 64f);

            TMP_Text metaTxt = CreateTMPText("CircuitMetaText", cardTemplate.transform, "3 serie  •  Riposo es. 20s  •  Riposo serie 60s", 26, FontStyles.Normal, ColorMutedText, TextAlignmentOptions.Left);
            RectTransform mtRt = metaTxt.rectTransform;
            mtRt.anchorMin = new Vector2(0f, 1f); mtRt.anchorMax = new Vector2(1f, 1f); mtRt.pivot = new Vector2(0.5f, 1f);
            mtRt.anchoredPosition = new Vector2(0f, -154f);
            mtRt.sizeDelta = new Vector2(-64f, 40f);

            GameObject actRow = CreateUIObject("ActionsRow", cardTemplate.transform);
            RectTransform arRt = actRow.GetComponent<RectTransform>();
            arRt.anchorMin = new Vector2(0f, 0f); arRt.anchorMax = new Vector2(1f, 0f); arRt.pivot = new Vector2(0.5f, 0f);
            arRt.anchoredPosition = new Vector2(0f, 22f);
            arRt.sizeDelta = new Vector2(-64f, 84f);

            Button startBtn = CreatePillButton("StartSavedCircuitBtn", actRow.transform, "Avvia", 32, MintStart, MintEnd, Color.white, sprites.pill, new Vector2(300f, 82f));
            RectTransform sbRt = startBtn.GetComponent<RectTransform>();
            sbRt.anchorMin = new Vector2(0f, 0.5f); sbRt.anchorMax = new Vector2(0f, 0.5f); sbRt.pivot = new Vector2(0f, 0.5f);
            sbRt.anchoredPosition = Vector2.zero;

            Button delBtn = CreateCircleIconButton("DeleteSavedCircuitBtn", actRow.transform, "X", 34, CoralStart, CoralEnd, Color.white, sprites.circle, 78f);
            RectTransform dbRt = delBtn.GetComponent<RectTransform>();
            dbRt.anchorMin = new Vector2(1f, 0.5f); dbRt.anchorMax = new Vector2(1f, 0.5f); dbRt.pivot = new Vector2(1f, 0.5f);
            dbRt.anchoredPosition = Vector2.zero;

            cardTemplate.SetActive(false);
            return panel;
        }

        private static GameObject BuildProfilePanel(
            Transform parent,
            ThemeSprites sprites,
            out TMP_Text genderText,
            out TMP_Text goalText,
            out TMP_Text areasText,
            out TMP_Text lastPainText,
            out Button editProfileBtn,
            out Button backButton)
        {
            GameObject panel = CreateGradientBackdropPanel("ProfilePanel", parent);
            BuildSubScreenHeader(panel.transform, sprites, "Profilo", out backButton);

            GameObject card = CreateCard("ProfileCard", panel.transform, sprites.card, ColorWhiteCard, new Vector2(920f, 1140f));
            RectTransform cardRt = card.GetComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f); cardRt.anchorMax = new Vector2(0.5f, 0.5f); cardRt.pivot = new Vector2(0.5f, 0.5f);
            cardRt.anchoredPosition = new Vector2(0f, -20f);

            GameObject badge = CreateUIObject("ProfileBadge", card.transform);
            SetTopCenterRect(badge.GetComponent<RectTransform>(), -58f, 140f, 140f);
            Image bImg = badge.AddComponent<Image>();
            bImg.sprite = sprites.circle;
            bImg.color = Color.white;
            badge.AddComponent<UIGradient>().SetColors(SkyStart, SkyEnd, UIGradient.Direction.Diagonal);
            AddSoftShadow(badge);
            TMP_Text bTxt = CreateTMPText("Icon", badge.transform, "P", 64, FontStyles.Bold, Color.white, TextAlignmentOptions.Center);
            StretchWithPadding(bTxt.rectTransform, 0f, 0f);

            TMP_Text header = CreateTMPText("ProfileHeader", card.transform, "Scheda Riabilitativa", 44, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            SetTopCenterRect(header.rectTransform, -225f, 800f, 64f);

            GameObject infoBox = CreateUIObject("ProfileInfoList", card.transform);
            SetTopCenterRect(infoBox.GetComponent<RectTransform>(), -325f, 800f, 540f);
            VerticalLayoutGroup vlg = infoBox.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 28f;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;

            genderText   = CreateProfileInfoRow("ProfileGenderText",   infoBox.transform, "Avatar 3D: Uomo");
            goalText     = CreateProfileInfoRow("ProfileGoalText",     infoBox.transform, "Obiettivo: 3 sessioni / settimana");
            areasText    = CreateProfileInfoRow("ProfileAreasText",    infoBox.transform, "Aree di riabilitazione: Nessuna");
            lastPainText = CreateProfileInfoRow("ProfileLastPainText", infoBox.transform, "Ultimo dolore (VAS): Nessuna valutazione");

            editProfileBtn = CreatePillButton("ProfileEditButton", card.transform, "Modifica Profilo", 38, MintStart, MintEnd, Color.white, sprites.pill, new Vector2(540f, 126f));
            RectTransform epRt = editProfileBtn.GetComponent<RectTransform>();
            epRt.anchorMin = new Vector2(0.5f, 0f); epRt.anchorMax = new Vector2(0.5f, 0f); epRt.pivot = new Vector2(0.5f, 0f);
            epRt.anchoredPosition = new Vector2(0f, 70f);

            return panel;
        }

        private static TMP_Text CreateProfileInfoRow(string name, Transform parent, string placeholder)
        {
            TMP_Text txt = CreateTMPText(name, parent, placeholder, 32, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Left);
            txt.textWrappingMode = TextWrappingModes.Normal;
            txt.rectTransform.sizeDelta = new Vector2(800f, 105f);
            return txt;
        }

        #endregion

        #region Exercise Setup Panel (Reps / Sets / Rest)

        private static GameObject BuildExerciseSetupPanel(
            Transform parent,
            ThemeSprites sprites,
            out TMP_Text setupExerciseTitleText,
            out TMP_Text setupRepsValueText, out Button setupRepsMinusBtn, out Button setupRepsPlusBtn,
            out TMP_Text setupSetsValueText, out Button setupSetsMinusBtn, out Button setupSetsPlusBtn,
            out TMP_Text setupRestValueText, out Button setupRestMinusBtn, out Button setupRestPlusBtn,
            out Button setupStartBtn, out Button setupBackBtn)
        {
            GameObject panel = CreateGradientBackdropPanel("ExerciseSetupPanel", parent);
            BuildSubScreenHeader(panel.transform, sprites, "Imposta Sessione", out setupBackBtn);

            GameObject card = CreateCard("SetupCard", panel.transform, sprites.card, ColorWhiteCard, new Vector2(920f, 1180f));
            RectTransform cardRt = card.GetComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f);
            cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.pivot = new Vector2(0.5f, 0.5f);
            cardRt.anchoredPosition = new Vector2(0f, -40f);

            setupExerciseTitleText = CreateTMPText("SetupExerciseTitle", card.transform, "Air Squat", 52, FontStyles.Bold, ColorTealAccent, TextAlignmentOptions.Center);
            SetTopCenterRect(setupExerciseTitleText.rectTransform, -65f, 820f, 75f);

            TMP_Text hint = CreateTMPText("SetupHintText", card.transform, "Personalizza ripetizioni, serie e recupero", 30, FontStyles.Normal, ColorMutedText, TextAlignmentOptions.Center);
            SetTopCenterRect(hint.rectTransform, -150f, 820f, 50f);

            GameObject rowsGo = CreateUIObject("SetupRows", card.transform);
            RectTransform rowsRt = rowsGo.GetComponent<RectTransform>();
            rowsRt.anchorMin = new Vector2(0.5f, 0.5f);
            rowsRt.anchorMax = new Vector2(0.5f, 0.5f);
            rowsRt.pivot = new Vector2(0.5f, 0.5f);
            rowsRt.anchoredPosition = new Vector2(0f, 15f);
            rowsRt.sizeDelta = new Vector2(800f, 590f);

            VerticalLayoutGroup vlg = rowsGo.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 42f;
            vlg.childAlignment = TextAnchor.MiddleCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            CreateStepperRow("Row_Reps", rowsGo.transform, "Ripetizioni per serie", "10", sprites, out setupRepsMinusBtn, out setupRepsValueText, out setupRepsPlusBtn);
            CreateStepperRow("Row_Sets", rowsGo.transform, "Numero di serie",       "3",  sprites, out setupSetsMinusBtn, out setupSetsValueText, out setupSetsPlusBtn);
            CreateStepperRow("Row_Rest", rowsGo.transform, "Riposo tra le serie",   "30s", sprites, out setupRestMinusBtn, out setupRestValueText, out setupRestPlusBtn);

            setupStartBtn = CreatePillButton("SetupContinueButton", card.transform, "Vai all'Allenamento", 38, MintStart, MintEnd, Color.white, sprites.pill, new Vector2(540f, 130f));
            RectTransform startRt = setupStartBtn.GetComponent<RectTransform>();
            startRt.anchorMin = new Vector2(0.5f, 0f);
            startRt.anchorMax = new Vector2(0.5f, 0f);
            startRt.pivot = new Vector2(0.5f, 0f);
            startRt.anchoredPosition = new Vector2(0f, 70f);

            return panel;
        }

        private static void CreateStepperRow(
            string name,
            Transform parent,
            string label,
            string defaultVal,
            ThemeSprites sprites,
            out Button minusBtn,
            out TMP_Text valueText,
            out Button plusBtn)
        {
            GameObject row = CreateCard(name, parent, sprites.card, new Color(0.94f, 0.98f, 0.97f, 1f), new Vector2(800f, 165f), addShadow: false);

            TMP_Text lbl = CreateTMPText("Label", row.transform, label, 30, FontStyles.Bold, ColorMutedText, TextAlignmentOptions.Center);
            SetTopCenterRect(lbl.rectTransform, -16f, 740f, 44f);

            GameObject ctrlRow = CreateUIObject("Controls", row.transform);
            RectTransform ctrlRt = ctrlRow.GetComponent<RectTransform>();
            ctrlRt.anchorMin = new Vector2(0.5f, 0f);
            ctrlRt.anchorMax = new Vector2(0.5f, 0f);
            ctrlRt.pivot = new Vector2(0.5f, 0f);
            ctrlRt.anchoredPosition = new Vector2(0f, 16f);
            ctrlRt.sizeDelta = new Vector2(540f, 88f);

            minusBtn = CreateCircleIconButton("MinusBtn", ctrlRow.transform, "−", 52, SoftPillStart, SoftPillEnd, ColorDarkText, sprites.circle, 86f);
            RectTransform mRt = minusBtn.GetComponent<RectTransform>();
            mRt.anchorMin = new Vector2(0f, 0.5f);
            mRt.anchorMax = new Vector2(0f, 0.5f);
            mRt.pivot = new Vector2(0f, 0.5f);
            mRt.anchoredPosition = Vector2.zero;

            valueText = CreateTMPText("ValueText", ctrlRow.transform, defaultVal, 42, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            valueText.enableAutoSizing = true;
            valueText.fontSizeMin = 24f;
            valueText.fontSizeMax = 44f;
            RectTransform vRt = valueText.rectTransform;
            vRt.anchorMin = new Vector2(0.5f, 0.5f);
            vRt.anchorMax = new Vector2(0.5f, 0.5f);
            vRt.pivot = new Vector2(0.5f, 0.5f);
            vRt.anchoredPosition = Vector2.zero;
            vRt.sizeDelta = new Vector2(330f, 68f);

            plusBtn = CreateCircleIconButton("PlusBtn", ctrlRow.transform, "+", 52, MintStart, MintEnd, Color.white, sprites.circle, 86f);
            RectTransform pRt = plusBtn.GetComponent<RectTransform>();
            pRt.anchorMin = new Vector2(1f, 0.5f);
            pRt.anchorMax = new Vector2(1f, 0.5f);
            pRt.pivot = new Vector2(1f, 0.5f);
            pRt.anchoredPosition = Vector2.zero;
        }

        #endregion

        #region Workout Panel + Overlays (Ready / Countdown / Rest / Guide)

        private static GameObject BuildWorkoutPanel(
            Transform parent,
            ThemeSprites sprites,
            out TMP_Text exerciseTitleText,
            out TMP_Text timerText,
            out Button helpButton,
            out ExerciseGuideModal guideModal,
            out Image repCardBackground,
            out TMP_Text setCounterText,
            out TMP_Text repCountText,
            out Image matchBarFill,
            out TMP_Text matchPercentText,
            out GameObject correctionBanner,
            out Image correctionBannerBg,
            out TMP_Text correctionMessageText,
            out Button endWorkoutButton,
            out Button rotateAvatarButton,
            out GameObject readyOverlay,
            out Button startCountdownBtn,
            out TMP_Text readySummaryText,
            out GameObject countdownOverlay,
            out TMP_Text countdownNumberText,
            out TMP_Text countdownLabelText,
            out GameObject restOverlay,
            out TMP_Text restTimerText,
            out TMP_Text restNextSetText,
            out Button skipRestBtn)
        {
            GameObject panel = CreateFullStretchPanel("WorkoutPanel", parent, new Color(0f, 0f, 0f, 0f));

            // --- Top Bar ---
            GameObject topBar = CreateUIObject("TopBar", panel.transform);
            RectTransform topRt = topBar.GetComponent<RectTransform>();
            topRt.anchorMin = new Vector2(0f, 1f);
            topRt.anchorMax = new Vector2(1f, 1f);
            topRt.pivot = new Vector2(0.5f, 1f);
            topRt.anchoredPosition = Vector2.zero;
            topRt.sizeDelta = new Vector2(0f, 195f);

            Image topBg = topBar.AddComponent<Image>();
            topBg.color = ColorHudTopBar;

            // Left: Round '?' Help Button (Pokémon GO style)
            helpButton = CreateCircleHelpButton("HelpButton", topBar.transform, sprites.circle, 96f);
            RectTransform helpRt = helpButton.GetComponent<RectTransform>();
            helpRt.anchorMin = new Vector2(0f, 0.5f);
            helpRt.anchorMax = new Vector2(0f, 0.5f);
            helpRt.pivot = new Vector2(0f, 0.5f);
            helpRt.anchoredPosition = new Vector2(45f, 0f);

            // Center: Exercise Title & Timer
            exerciseTitleText = CreateTMPText("ExerciseTitleText", topBar.transform, "Air Squat", 46, FontStyles.Bold, Color.white, TextAlignmentOptions.Center);
            RectTransform exTitleRt = exerciseTitleText.rectTransform;
            exTitleRt.anchorMin = new Vector2(0.5f, 0.5f);
            exTitleRt.anchorMax = new Vector2(0.5f, 0.5f);
            exTitleRt.pivot = new Vector2(0.5f, 0.5f);
            exTitleRt.anchoredPosition = new Vector2(0f, 22f);
            exTitleRt.sizeDelta = new Vector2(480f, 62f);

            timerText = CreateTMPText("TimerText", topBar.transform, "00:00", 36, FontStyles.Normal, MintStart, TextAlignmentOptions.Center);
            RectTransform timerRt = timerText.rectTransform;
            timerRt.anchorMin = new Vector2(0.5f, 0.5f);
            timerRt.anchorMax = new Vector2(0.5f, 0.5f);
            timerRt.pivot = new Vector2(0.5f, 0.5f);
            timerRt.anchoredPosition = new Vector2(0f, -36f);
            timerRt.sizeDelta = new Vector2(260f, 48f);

            // Right: Pill 'Termina' Button
            endWorkoutButton = CreatePillButton("EndWorkoutButton", topBar.transform, "Termina", 32, CoralStart, CoralEnd, Color.white, sprites.pill, new Vector2(224f, 88f));
            RectTransform endRt = endWorkoutButton.GetComponent<RectTransform>();
            endRt.anchorMin = new Vector2(1f, 0.5f);
            endRt.anchorMax = new Vector2(1f, 0.5f);
            endRt.pivot = new Vector2(1f, 0.5f);
            endRt.anchoredPosition = new Vector2(-42f, 0f);

            // --- Rep & Set Counter Card ---
            GameObject repCard = CreateCard("RepCounterCard", panel.transform, sprites.card, ColorHudLightCard, new Vector2(420f, 215f));
            repCardBackground = repCard.GetComponent<Image>();
            SetTopCenterRect(repCard.GetComponent<RectTransform>(), -230f, 420f, 215f);

            setCounterText = CreateTMPText("SetCounterText", repCard.transform, "SERIE 1 / 3", 28, FontStyles.Bold, ColorTealAccent, TextAlignmentOptions.Center);
            SetTopCenterRect(setCounterText.rectTransform, -20f, 360f, 42f);

            repCountText = CreateTMPText("RepCountText", repCard.transform, "0 / 10", 82, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            RectTransform repValRt = repCountText.rectTransform;
            repValRt.anchorMin = new Vector2(0.5f, 0f);
            repValRt.anchorMax = new Vector2(0.5f, 0f);
            repValRt.pivot = new Vector2(0.5f, 0f);
            repValRt.anchoredPosition = new Vector2(0f, 22f);
            repValRt.sizeDelta = new Vector2(380f, 115f);

            // --- Orientation Toggle Pill Button (Portrait / Landscape during Workout) ---
            rotateAvatarButton = CreatePillButton("RotateAvatarButton", panel.transform, "Orizzontale", 28, SoftPillStart, SoftPillEnd, ColorDarkText, sprites.pill, new Vector2(235f, 76f));
            RectTransform rotRt = rotateAvatarButton.GetComponent<RectTransform>();
            rotRt.anchorMin = new Vector2(1f, 1f);
            rotRt.anchorMax = new Vector2(1f, 1f);
            rotRt.pivot = new Vector2(1f, 1f);
            rotRt.anchoredPosition = new Vector2(-36f, -230f);

            // --- Correction Banner (Pill) ---
            correctionBanner = CreateUIObject("CorrectionBanner", panel.transform);
            RectTransform bannerRt = correctionBanner.GetComponent<RectTransform>();
            bannerRt.anchorMin = new Vector2(0.5f, 0f);
            bannerRt.anchorMax = new Vector2(0.5f, 0f);
            bannerRt.pivot = new Vector2(0.5f, 0f);
            bannerRt.anchoredPosition = new Vector2(0f, 330f);
            bannerRt.sizeDelta = new Vector2(940f, 128f);

            correctionBannerBg = correctionBanner.AddComponent<Image>();
            ConfigureRoundPillImage(correctionBannerBg, sprites.pill, 128f);
            correctionBannerBg.color = CoralEnd;
            AddSoftShadow(correctionBanner);

            correctionMessageText = CreateTMPText("CorrectionMessageText", correctionBanner.transform, "Correggi la postura", 36, FontStyles.Bold, Color.white, TextAlignmentOptions.Center);
            correctionMessageText.textWrappingMode = TextWrappingModes.Normal;
            StretchWithPadding(correctionMessageText.rectTransform, 44f, 14f);
            correctionBanner.SetActive(false);

            // --- Posture Match % Bar Card ---
            GameObject matchCard = CreateCard("MatchBarCard", panel.transform, sprites.card, ColorHudLightCard, new Vector2(960f, 175f));
            RectTransform matchCardRt = matchCard.GetComponent<RectTransform>();
            matchCardRt.anchorMin = new Vector2(0.5f, 0f);
            matchCardRt.anchorMax = new Vector2(0.5f, 0f);
            matchCardRt.pivot = new Vector2(0.5f, 0f);
            matchCardRt.anchoredPosition = new Vector2(0f, 110f);

            TMP_Text matchLabel = CreateTMPText("MatchLabel", matchCard.transform, "POSTURE MATCH", 30, FontStyles.Bold, ColorMutedText, TextAlignmentOptions.Left);
            RectTransform matchLabelRt = matchLabel.rectTransform;
            matchLabelRt.anchorMin = new Vector2(0f, 1f);
            matchLabelRt.anchorMax = new Vector2(0f, 1f);
            matchLabelRt.pivot = new Vector2(0f, 1f);
            matchLabelRt.anchoredPosition = new Vector2(40f, -24f);
            matchLabelRt.sizeDelta = new Vector2(520f, 48f);

            matchPercentText = CreateTMPText("MatchPercentText", matchCard.transform, "100%", 44, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Right);
            RectTransform matchPctRt = matchPercentText.rectTransform;
            matchPctRt.anchorMin = new Vector2(1f, 1f);
            matchPctRt.anchorMax = new Vector2(1f, 1f);
            matchPctRt.pivot = new Vector2(1f, 1f);
            matchPctRt.anchoredPosition = new Vector2(-40f, -18f);
            matchPctRt.sizeDelta = new Vector2(240f, 58f);

            GameObject barTrack = CreateUIObject("MatchBarTrack", matchCard.transform);
            RectTransform trackRt = barTrack.GetComponent<RectTransform>();
            trackRt.anchorMin = new Vector2(0.5f, 0f);
            trackRt.anchorMax = new Vector2(0.5f, 0f);
            trackRt.pivot = new Vector2(0.5f, 0f);
            trackRt.anchoredPosition = new Vector2(0f, 34f);
            trackRt.sizeDelta = new Vector2(880f, 44f);

            Image trackImg = barTrack.AddComponent<Image>();
            ConfigureRoundPillImage(trackImg, sprites.pill, 44f);
            trackImg.color = ColorTrackBg;
            barTrack.AddComponent<RectMask2D>();

            GameObject barFillGo = CreateUIObject("MatchBarFill", barTrack.transform);
            StretchWithPadding(barFillGo.GetComponent<RectTransform>(), 0f, 0f);

            matchBarFill = barFillGo.AddComponent<Image>();
            ConfigureRoundPillImage(matchBarFill, sprites.pill, 44f);
            matchBarFill.color = MintEnd;

            // --- Ready Overlay (below TopBar so '?' and 'Termina' remain always clickable) ---
            readyOverlay = CreateFullStretchPanel("ReadyOverlay", panel.transform, new Color(0.05f, 0.14f, 0.18f, 0.42f));
            readyOverlay.GetComponent<RectTransform>().offsetMax = new Vector2(0f, -195f);
            GameObject readyCard = CreateCard("ReadyCard", readyOverlay.transform, sprites.card, ColorWhiteCard, new Vector2(840f, 500f));
            RectTransform readyCardRt = readyCard.GetComponent<RectTransform>();
            readyCardRt.anchorMin = new Vector2(0.5f, 0.5f);
            readyCardRt.anchorMax = new Vector2(0.5f, 0.5f);
            readyCardRt.pivot = new Vector2(0.5f, 0.5f);
            readyCardRt.anchoredPosition = Vector2.zero;

            TMP_Text readyTitle = CreateTMPText("ReadyTitle", readyCard.transform, "Pronto a iniziare?", 46, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            SetTopCenterRect(readyTitle.rectTransform, -52f, 760f, 64f);

            readySummaryText = CreateTMPText("ReadySummaryText", readyCard.transform, "3 serie × 10 reps  •  Riposo 30s", 32, FontStyles.Bold, ColorTealAccent, TextAlignmentOptions.Center);
            SetTopCenterRect(readySummaryText.rectTransform, -135f, 760f, 48f);

            TMP_Text readyHint = CreateTMPText("ReadyHint", readyCard.transform, "Posizionati nell'inquadratura e premi il pulsante per avviare il conto alla rovescia di 5 secondi.", 27, FontStyles.Normal, ColorMutedText, TextAlignmentOptions.Center);
            readyHint.textWrappingMode = TextWrappingModes.Normal;
            SetTopCenterRect(readyHint.rectTransform, -195f, 740f, 140f);

            startCountdownBtn = CreatePillButton("StartCountdownButton", readyCard.transform, "INIZIA (5s)", 40, MintStart, MintEnd, Color.white, sprites.pill, new Vector2(540f, 128f));
            RectTransform scRt = startCountdownBtn.GetComponent<RectTransform>();
            scRt.anchorMin = new Vector2(0.5f, 0f);
            scRt.anchorMax = new Vector2(0.5f, 0f);
            scRt.pivot = new Vector2(0.5f, 0f);
            scRt.anchoredPosition = new Vector2(0f, 54f);
            readyOverlay.SetActive(false);

            // --- 5s Countdown Overlay (below TopBar so '?' and 'Termina' remain clickable) ---
            countdownOverlay = CreateFullStretchPanel("CountdownOverlay", panel.transform, new Color(0.05f, 0.14f, 0.18f, 0.52f));
            countdownOverlay.GetComponent<RectTransform>().offsetMax = new Vector2(0f, -195f);

            GameObject cdBadge = CreateUIObject("CountdownCircle", countdownOverlay.transform);
            RectTransform cdRt = cdBadge.GetComponent<RectTransform>();
            cdRt.anchorMin = new Vector2(0.5f, 0.5f);
            cdRt.anchorMax = new Vector2(0.5f, 0.5f);
            cdRt.pivot = new Vector2(0.5f, 0.5f);
            cdRt.anchoredPosition = new Vector2(0f, 40f);
            cdRt.sizeDelta = new Vector2(360f, 360f);

            Image cdImg = cdBadge.AddComponent<Image>();
            cdImg.sprite = sprites.circle;
            cdImg.color = Color.white;
            cdBadge.AddComponent<UIGradient>().SetColors(MintStart, MintEnd, UIGradient.Direction.Diagonal);
            AddSoftShadow(cdBadge);

            countdownNumberText = CreateTMPText("CountdownNumberText", cdBadge.transform, "5", 180, FontStyles.Bold, Color.white, TextAlignmentOptions.Center);
            StretchWithPadding(countdownNumberText.rectTransform, 0f, 0f);

            countdownLabelText = CreateTMPText("CountdownLabelText", countdownOverlay.transform, "Preparati — Serie 1 / 3", 40, FontStyles.Bold, Color.white, TextAlignmentOptions.Center);
            RectTransform cdLblRt = countdownLabelText.rectTransform;
            cdLblRt.anchorMin = new Vector2(0.5f, 0.5f);
            cdLblRt.anchorMax = new Vector2(0.5f, 0.5f);
            cdLblRt.pivot = new Vector2(0.5f, 0.5f);
            cdLblRt.anchoredPosition = new Vector2(0f, -210f);
            cdLblRt.sizeDelta = new Vector2(820f, 64f);
            countdownOverlay.SetActive(false);

            // --- Rest Timer Overlay (below TopBar so '?' and 'Termina' remain clickable) ---
            restOverlay = CreateFullStretchPanel("RestOverlay", panel.transform, ColorModalDim);
            restOverlay.GetComponent<RectTransform>().offsetMax = new Vector2(0f, -195f);
            GameObject restCard = CreateCard("RestCard", restOverlay.transform, sprites.card, ColorWhiteCard, new Vector2(840f, 640f));
            RectTransform restCardRt = restCard.GetComponent<RectTransform>();
            restCardRt.anchorMin = new Vector2(0.5f, 0.5f);
            restCardRt.anchorMax = new Vector2(0.5f, 0.5f);
            restCardRt.pivot = new Vector2(0.5f, 0.5f);
            restCardRt.anchoredPosition = Vector2.zero;

            TMP_Text restTitle = CreateTMPText("RestTitle", restCard.transform, "Riposo", 52, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            SetTopCenterRect(restTitle.rectTransform, -58f, 740f, 70f);

            restTimerText = CreateTMPText("RestTimerText", restCard.transform, "00:30", 128, FontStyles.Bold, ColorTealAccent, TextAlignmentOptions.Center);
            RectTransform restTmRt = restTimerText.rectTransform;
            restTmRt.anchorMin = new Vector2(0.5f, 0.5f);
            restTmRt.anchorMax = new Vector2(0.5f, 0.5f);
            restTmRt.pivot = new Vector2(0.5f, 0.5f);
            restTmRt.anchoredPosition = new Vector2(0f, 30f);
            restTmRt.sizeDelta = new Vector2(700f, 150f);

            restNextSetText = CreateTMPText("RestNextSetText", restCard.transform, "Prossima serie: 2 / 3", 34, FontStyles.Bold, ColorMutedText, TextAlignmentOptions.Center);
            RectTransform nextSetRt = restNextSetText.rectTransform;
            nextSetRt.anchorMin = new Vector2(0.5f, 0.5f);
            nextSetRt.anchorMax = new Vector2(0.5f, 0.5f);
            nextSetRt.pivot = new Vector2(0.5f, 0.5f);
            nextSetRt.anchoredPosition = new Vector2(0f, -80f);
            nextSetRt.sizeDelta = new Vector2(740f, 54f);

            skipRestBtn = CreatePillButton("SkipRestButton", restCard.transform, "Salta Riposo", 38, SkyStart, SkyEnd, Color.white, sprites.pill, new Vector2(540f, 120f));
            RectTransform skipRt = skipRestBtn.GetComponent<RectTransform>();
            skipRt.anchorMin = new Vector2(0.5f, 0f);
            skipRt.anchorMax = new Vector2(0.5f, 0f);
            skipRt.pivot = new Vector2(0.5f, 0f);
            skipRt.anchoredPosition = new Vector2(0f, 58f);
            restOverlay.SetActive(false);

            // --- Exercise Guide Modal (Topmost) ---
            guideModal = BuildExerciseGuideModal(panel.transform, sprites);

            return panel;
        }

        private static ExerciseGuideModal BuildExerciseGuideModal(Transform parent, ThemeSprites sprites)
        {
            GameObject modalRoot = CreateFullStretchPanel("ExerciseGuideModal", parent, ColorModalDim);
            ExerciseGuideModal modal = modalRoot.AddComponent<ExerciseGuideModal>();

            GameObject card = CreateCard("GuideCard", modalRoot.transform, sprites.card, ColorWhiteCard, new Vector2(930f, 1480f));
            RectTransform cardRt = card.GetComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f);
            cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.pivot = new Vector2(0.5f, 0.5f);
            cardRt.anchoredPosition = Vector2.zero;

            TMP_Text titleText = CreateTMPText("GuideTitleText", card.transform, "Guida: Air Squat", 46, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            SetTopCenterRect(titleText.rectTransform, -48f, 840f, 70f);

            // Video Preview Box
            GameObject videoContainer = CreateCard("VideoContainer", card.transform, sprites.card, new Color(0.08f, 0.14f, 0.20f, 1f), new Vector2(830f, 420f), addShadow: false);
            SetTopCenterRect(videoContainer.GetComponent<RectTransform>(), -138f, 830f, 420f);
            videoContainer.AddComponent<RectMask2D>();

            GameObject videoRawGo = CreateUIObject("VideoDisplay", videoContainer.transform);
            StretchWithPadding(videoRawGo.GetComponent<RectTransform>(), 0f, 0f);
            RawImage videoDisplay = videoRawGo.AddComponent<RawImage>();
            videoDisplay.color = Color.white;
            videoRawGo.SetActive(false);

            VideoPlayer videoPlayer = videoContainer.AddComponent<VideoPlayer>();
            videoPlayer.playOnAwake = false;
            videoPlayer.isLooping = true;

            GameObject placeholder = CreateUIObject("VideoPlaceholder", videoContainer.transform);
            StretchWithPadding(placeholder.GetComponent<RectTransform>(), 30f, 30f);
            TMP_Text placeholderText = CreateTMPText("PlaceholderText", placeholder.transform, "Video dimostrativo", 32, FontStyles.Normal, new Color(0.78f, 0.88f, 0.92f, 1f), TextAlignmentOptions.Center);
            placeholderText.textWrappingMode = TextWrappingModes.Normal;
            StretchWithPadding(placeholderText.rectTransform, 10f, 10f);

            // Tabs Row (Pill Tabs)
            GameObject tabsRow = CreateUIObject("TabsRow", card.transform);
            SetTopCenterRect(tabsRow.GetComponent<RectTransform>(), -588f, 830f, 84f);

            HorizontalLayoutGroup tabsHlg = tabsRow.AddComponent<HorizontalLayoutGroup>();
            tabsHlg.spacing = 14f;
            tabsHlg.childAlignment = TextAnchor.MiddleCenter;
            tabsHlg.childControlWidth = true;
            tabsHlg.childControlHeight = true;
            tabsHlg.childForceExpandWidth = true;
            tabsHlg.childForceExpandHeight = true;

            string[] defaultTabTitles = { "Esecuzione", "Errori Comuni", "Consigli" };
            Button[] tabButtons = new Button[3];
            TMP_Text[] tabLabels = new TMP_Text[3];
            Image[] tabBgs = new Image[3];

            for (int i = 0; i < 3; i++)
            {
                Button tabBtn = CreateFlatPillButton($"Tab_{i}", tabsRow.transform, defaultTabTitles[i], 28, new Color(0.89f, 0.94f, 0.96f, 1f), ColorDarkText, sprites.pill, new Vector2(260f, 84f));
                tabButtons[i] = tabBtn;
                tabBgs[i] = tabBtn.GetComponent<Image>();
                tabLabels[i] = tabBtn.GetComponentInChildren<TMP_Text>();
            }

            // Scrollable Content Area
            GameObject scrollGo = CreateCard("GuideScrollView", card.transform, sprites.card, new Color(0.94f, 0.98f, 0.97f, 1f), new Vector2(830f, 470f), addShadow: false);
            SetTopCenterRect(scrollGo.GetComponent<RectTransform>(), -696f, 830f, 470f);

            ScrollRect scrollRect = scrollGo.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 35f;

            GameObject viewport = CreateUIObject("Viewport", scrollGo.transform);
            StretchWithPadding(viewport.GetComponent<RectTransform>(), 28f, 22f);
            viewport.AddComponent<RectMask2D>();
            scrollRect.viewport = viewport.GetComponent<RectTransform>();

            GameObject contentGo = CreateUIObject("Content", viewport.transform);
            RectTransform contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.anchoredPosition = Vector2.zero;
            contentRt.sizeDelta = new Vector2(0f, 420f);

            ContentSizeFitter csf = contentGo.AddComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            VerticalLayoutGroup contentVlg = contentGo.AddComponent<VerticalLayoutGroup>();
            contentVlg.childControlWidth = true;
            contentVlg.childControlHeight = true;
            contentVlg.childForceExpandWidth = true;
            contentVlg.childForceExpandHeight = false;

            TMP_Text bodyText = CreateTMPText("GuideBodyText", contentGo.transform, "Istruzioni esercizio...", 32, FontStyles.Normal, ColorDarkText, TextAlignmentOptions.TopLeft);
            bodyText.textWrappingMode = TextWrappingModes.Normal;
            scrollRect.content = contentRt;

            // Pagination Row (<  • • •  >)
            GameObject navRow = CreateUIObject("TabNavigationRow", card.transform);
            RectTransform navRt = navRow.GetComponent<RectTransform>();
            navRt.anchorMin = new Vector2(0.5f, 0f);
            navRt.anchorMax = new Vector2(0.5f, 0f);
            navRt.pivot = new Vector2(0.5f, 0f);
            navRt.anchoredPosition = new Vector2(0f, 200f);
            navRt.sizeDelta = new Vector2(540f, 76f);

            Button prevBtn = CreateCircleIconButton("PrevTabButton", navRow.transform, "<", 38, SoftPillStart, SoftPillEnd, ColorDarkText, sprites.circle, 74f);
            RectTransform prevRt = prevBtn.GetComponent<RectTransform>();
            prevRt.anchorMin = new Vector2(0f, 0.5f);
            prevRt.anchorMax = new Vector2(0f, 0.5f);
            prevRt.pivot = new Vector2(0f, 0.5f);
            prevRt.anchoredPosition = Vector2.zero;

            Button nextBtn = CreateCircleIconButton("NextTabButton", navRow.transform, ">", 38, SoftPillStart, SoftPillEnd, ColorDarkText, sprites.circle, 74f);
            RectTransform nextRt = nextBtn.GetComponent<RectTransform>();
            nextRt.anchorMin = new Vector2(1f, 0.5f);
            nextRt.anchorMax = new Vector2(1f, 0.5f);
            nextRt.pivot = new Vector2(1f, 0.5f);
            nextRt.anchoredPosition = Vector2.zero;

            GameObject dotsRow = CreateUIObject("PageDots", navRow.transform);
            RectTransform dotsRt = dotsRow.GetComponent<RectTransform>();
            dotsRt.anchorMin = new Vector2(0.5f, 0.5f);
            dotsRt.anchorMax = new Vector2(0.5f, 0.5f);
            dotsRt.pivot = new Vector2(0.5f, 0.5f);
            dotsRt.anchoredPosition = Vector2.zero;
            dotsRt.sizeDelta = new Vector2(140f, 30f);

            HorizontalLayoutGroup dotsHlg = dotsRow.AddComponent<HorizontalLayoutGroup>();
            dotsHlg.spacing = 22f;
            dotsHlg.childAlignment = TextAnchor.MiddleCenter;
            dotsHlg.childControlWidth = false;
            dotsHlg.childControlHeight = false;

            Image[] pageDots = new Image[3];
            for (int i = 0; i < 3; i++)
            {
                GameObject dotGo = CreateUIObject($"Dot_{i}", dotsRow.transform);
                dotGo.GetComponent<RectTransform>().sizeDelta = new Vector2(22f, 22f);
                Image dotImg = dotGo.AddComponent<Image>();
                dotImg.sprite = sprites.circle;
                dotImg.color = i == 0 ? ColorTealAccent : ColorTrackBg;
                pageDots[i] = dotImg;
            }

            // Bottom Pokémon GO Mint-Turquoise Pill 'OK' Button
            Button closeBtn = CreatePillButton("CloseGuideButton", card.transform, "OK", 42, MintStart, MintEnd, Color.white, sprites.pill, new Vector2(480f, 114f));
            RectTransform closeRt = closeBtn.GetComponent<RectTransform>();
            closeRt.anchorMin = new Vector2(0.5f, 0f);
            closeRt.anchorMax = new Vector2(0.5f, 0f);
            closeRt.pivot = new Vector2(0.5f, 0f);
            closeRt.anchoredPosition = new Vector2(0f, 52f);

            SerializedObject modalSo = new SerializedObject(modal);
            modalSo.FindProperty("modalRoot").objectReferenceValue = modalRoot;
            modalSo.FindProperty("titleText").objectReferenceValue = titleText;
            modalSo.FindProperty("closeButton").objectReferenceValue = closeBtn;
            modalSo.FindProperty("videoDisplay").objectReferenceValue = videoDisplay;
            modalSo.FindProperty("videoPlayer").objectReferenceValue = videoPlayer;
            modalSo.FindProperty("videoPlaceholder").objectReferenceValue = placeholder;
            modalSo.FindProperty("videoPlaceholderText").objectReferenceValue = placeholderText;
            modalSo.FindProperty("activeTabColor").colorValue = ColorTealAccent;
            modalSo.FindProperty("activeDotColor").colorValue = ColorTealAccent;

            SerializedProperty videosProp = modalSo.FindProperty("exerciseVideos");
            videosProp.arraySize = SupportedExercises.Length;
            for (int i = 0; i < SupportedExercises.Length; i++)
            {
                SerializedProperty entry = videosProp.GetArrayElementAtIndex(i);
                entry.FindPropertyRelative("exercise").enumValueIndex = (int)SupportedExercises[i];
                entry.FindPropertyRelative("clip").objectReferenceValue = null;
            }

            SetObjectArrayProperty(modalSo.FindProperty("tabButtons"), tabButtons);
            SetObjectArrayProperty(modalSo.FindProperty("tabButtonLabels"), tabLabels);
            SetObjectArrayProperty(modalSo.FindProperty("tabButtonBackgrounds"), tabBgs);
            modalSo.FindProperty("contentScrollRect").objectReferenceValue = scrollRect;
            modalSo.FindProperty("contentBodyText").objectReferenceValue = bodyText;
            modalSo.FindProperty("prevTabButton").objectReferenceValue = prevBtn;
            modalSo.FindProperty("nextTabButton").objectReferenceValue = nextBtn;
            SetObjectArrayProperty(modalSo.FindProperty("pageDots"), pageDots);
            modalSo.ApplyModifiedPropertiesWithoutUndo();

            modalRoot.SetActive(false);
            return modal;
        }

        #endregion

        #region Summary Panel (Simplified)

        private static GameObject BuildSummaryPanel(
            Transform parent,
            ThemeSprites sprites,
            out TMP_Text summaryExerciseText,
            out TMP_Text summaryRepsText,
            out TMP_Text summaryDurationText,
            out TMP_Text summaryAvgMatchText,
            out TMP_Text summaryErrorsText,
            out Slider summaryPainSlider,
            out TMP_Text summaryPainValueText,
            out Button retryButton,
            out Button backToMenuButton)
        {
            GameObject panel = CreateGradientBackdropPanel("SummaryPanel", parent);

            GameObject card = CreateCard("SummaryCard", panel.transform, sprites.card, ColorWhiteCard, new Vector2(920f, 1220f));
            RectTransform cardRt = card.GetComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f);
            cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.pivot = new Vector2(0.5f, 0.5f);
            cardRt.anchoredPosition = Vector2.zero;

            TMP_Text header = CreateTMPText("SummaryTitle", card.transform, "Riepilogo Sessione", 52, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            SetTopCenterRect(header.rectTransform, -55f, 820f, 72f);

            summaryExerciseText = CreateTMPText("SummaryExerciseText", card.transform, "Air Squat", 40, FontStyles.Bold, ColorTealAccent, TextAlignmentOptions.Center);
            SetTopCenterRect(summaryExerciseText.rectTransform, -140f, 820f, 56f);

            GameObject statsGo = CreateUIObject("StatsContainer", card.transform);
            SetTopCenterRect(statsGo.GetComponent<RectTransform>(), -225f, 780f, 360f);

            VerticalLayoutGroup statsLayout = statsGo.AddComponent<VerticalLayoutGroup>();
            statsLayout.spacing = 22f;
            statsLayout.childAlignment = TextAnchor.MiddleLeft;
            statsLayout.childControlWidth = true;
            statsLayout.childControlHeight = false;
            statsLayout.childForceExpandWidth = true;
            statsLayout.childForceExpandHeight = false;

            summaryRepsText     = CreateStatRow("SummaryRepsText",     statsGo.transform, "Ripetizioni: 0");
            summaryDurationText = CreateStatRow("SummaryDurationText", statsGo.transform, "Durata: 00:00");
            summaryAvgMatchText = CreateStatRow("SummaryAvgMatchText", statsGo.transform, "Matching Medio: 0.0%");
            summaryErrorsText   = CreateStatRow("SummaryErrorsText",   statsGo.transform, "Correzioni Rilevate: 0");

            // VAS Pain Check-in Card (0-10)
            GameObject painCard = CreateCard("PainCheckinCard", card.transform, sprites.card, new Color(0.94f, 0.98f, 0.97f, 1f), new Vector2(800f, 210f), addShadow: false);
            SetTopCenterRect(painCard.GetComponent<RectTransform>(), -635f, 800f, 210f);

            summaryPainValueText = CreateTMPText("SummaryPainValueText", painCard.transform, "Dolore percepito (VAS): 0 / 10 — Nessun dolore", 30, FontStyles.Bold, ColorTealAccent, TextAlignmentOptions.Center);
            SetTopCenterRect(summaryPainValueText.rectTransform, -26f, 740f, 50f);

            summaryPainSlider = CreateSlider("SummaryPainSlider", painCard.transform, sprites, 0f, 10f, 0f);
            RectTransform psRt = summaryPainSlider.GetComponent<RectTransform>();
            psRt.anchorMin = new Vector2(0.5f, 0f); psRt.anchorMax = new Vector2(0.5f, 0f); psRt.pivot = new Vector2(0.5f, 0f);
            psRt.anchoredPosition = new Vector2(0f, 46f);
            psRt.sizeDelta = new Vector2(700f, 60f);

            GameObject btnRow = CreateUIObject("ButtonsRow", card.transform);
            RectTransform rowRt = btnRow.GetComponent<RectTransform>();
            rowRt.anchorMin = new Vector2(0.5f, 0f);
            rowRt.anchorMax = new Vector2(0.5f, 0f);
            rowRt.pivot = new Vector2(0.5f, 0f);
            rowRt.anchoredPosition = new Vector2(0f, 68f);
            rowRt.sizeDelta = new Vector2(780f, 124f);

            HorizontalLayoutGroup hlg = btnRow.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 32f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            retryButton = CreatePillButton("RetryButton", btnRow.transform, "Riprova", 38, MintStart, MintEnd, Color.white, sprites.pill, new Vector2(360f, 120f));
            backToMenuButton = CreatePillButton("BackToMenuButton", btnRow.transform, "Home", 38, SoftPillStart, SoftPillEnd, ColorDarkText, sprites.pill, new Vector2(360f, 120f));

            return panel;
        }

        #endregion

        #region Results Panel (Stats, Dropdown Filter & WhatsApp Date Groups)

        private static GameObject BuildResultsPanel(
            Transform parent,
            ThemeSprites sprites,
            out TMP_Text totalSessionsText,
            out TMP_Text totalRepsText,
            out TMP_Text globalAvgMatchText,
            out Button allFilterBtn, out Image allFilterBg, out TMP_Text allFilterLbl,
            out TMP_Dropdown exerciseDropdown,
            out Transform resultsListContainer,
            out GameObject dateHeaderTemplate,
            out GameObject resultCardTemplate,
            out GameObject resultsEmptyState,
            out Button backButton)
        {
            GameObject panel = CreateGradientBackdropPanel("ResultsPanel", parent);
            BuildSubScreenHeader(panel.transform, sprites, "Risultati", out backButton);

            // Aggregate Stats Card
            GameObject aggCard = CreateCard("AggregateStatsCard", panel.transform, sprites.card, ColorWhiteCard, new Vector2(980f, 175f));
            SetTopCenterRect(aggCard.GetComponent<RectTransform>(), -210f, 980f, 175f);

            HorizontalLayoutGroup aggHlg = aggCard.AddComponent<HorizontalLayoutGroup>();
            aggHlg.padding = new RectOffset(20, 20, 18, 18);
            aggHlg.spacing = 16f;
            aggHlg.childAlignment = TextAnchor.MiddleCenter;
            aggHlg.childControlWidth = true;
            aggHlg.childControlHeight = true;
            aggHlg.childForceExpandWidth = true;
            aggHlg.childForceExpandHeight = true;

            totalSessionsText  = CreateAggregateStatCol("Col_Sessions", aggCard.transform, "SESSIONI", "0");
            totalRepsText      = CreateAggregateStatCol("Col_Reps",     aggCard.transform, "REPS TOTALI", "0");
            globalAvgMatchText = CreateAggregateStatCol("Col_Match",    aggCard.transform, "MATCH MEDIO", "--");

            // Filter Bar: ONLY 2 controls ("Tutti" pill + Exercise Dropdown)
            GameObject filterRow = CreateUIObject("ResultsFilterBar", panel.transform);
            SetTopCenterRect(filterRow.GetComponent<RectTransform>(), -410f, 980f, 92f);

            allFilterBtn = CreateFlatPillButton("Filter_Tutti", filterRow.transform, "Tutti", 30, ColorTealAccent, Color.white, sprites.pill, new Vector2(260f, 88f));
            RectTransform afRt = allFilterBtn.GetComponent<RectTransform>();
            afRt.anchorMin = new Vector2(0f, 0.5f); afRt.anchorMax = new Vector2(0f, 0.5f); afRt.pivot = new Vector2(0f, 0.5f);
            afRt.anchoredPosition = Vector2.zero;
            allFilterBg = allFilterBtn.GetComponent<Image>();
            allFilterLbl = allFilterBtn.GetComponentInChildren<TMP_Text>();

            string[] dropdownOptions =
            {
                "Scegli esercizio...",
                WorkoutUIManager.GetExerciseDisplayName(ExerciseType.AirSquat),
                WorkoutUIManager.GetExerciseDisplayName(ExerciseType.PushUp),
                WorkoutUIManager.GetExerciseDisplayName(ExerciseType.Plank),
                WorkoutUIManager.GetExerciseDisplayName(ExerciseType.Situps),
                WorkoutUIManager.GetExerciseDisplayName(ExerciseType.KettlebellSwing),
                WorkoutUIManager.GetExerciseDisplayName(ExerciseType.Snatch),
                WorkoutUIManager.GetExerciseDisplayName(ExerciseType.Affondi),
                WorkoutUIManager.GetExerciseDisplayName(ExerciseType.ChildPose),
                WorkoutUIManager.GetExerciseDisplayName(ExerciseType.GluteBridge),
                WorkoutUIManager.GetExerciseDisplayName(ExerciseType.KneesToChest),
                "Circuito"
            };
            exerciseDropdown = CreateRoundedDropdown("ExerciseFilterDropdown", filterRow.transform, dropdownOptions, sprites, new Vector2(692f, 88f));
            RectTransform ddRt = exerciseDropdown.GetComponent<RectTransform>();
            ddRt.anchorMin = new Vector2(1f, 0.5f); ddRt.anchorMax = new Vector2(1f, 0.5f); ddRt.pivot = new Vector2(1f, 0.5f);
            ddRt.anchoredPosition = Vector2.zero;

            resultsEmptyState = CreateUIObject("ResultsEmptyState", panel.transform);
            RectTransform emptyRt = resultsEmptyState.GetComponent<RectTransform>();
            emptyRt.anchorMin = new Vector2(0.5f, 0.5f);
            emptyRt.anchorMax = new Vector2(0.5f, 0.5f);
            emptyRt.pivot = new Vector2(0.5f, 0.5f);
            emptyRt.anchoredPosition = new Vector2(0f, -120f);
            emptyRt.sizeDelta = new Vector2(840f, 220f);

            TMP_Text emptyTxt = CreateTMPText("EmptyText", resultsEmptyState.transform,
                "Nessuna sessione trovata.\nCompleta un allenamento per vedere qui lo storico dei tuoi risultati.",
                32, FontStyles.Normal, ColorMutedText, TextAlignmentOptions.Center);
            emptyTxt.textWrappingMode = TextWrappingModes.Normal;
            StretchWithPadding(emptyTxt.rectTransform, 10f, 10f);

            GameObject scrollGo = CreateUIObject("ResultsScrollView", panel.transform);
            RectTransform scrollRt = scrollGo.GetComponent<RectTransform>();
            scrollRt.anchorMin = Vector2.zero;
            scrollRt.anchorMax = Vector2.one;
            scrollRt.offsetMin = new Vector2(50f, 60f);
            scrollRt.offsetMax = new Vector2(-50f, -530f);

            // Ensure FilterBar renders above ScrollView so dropdown list is never clipped behind cards
            filterRow.transform.SetAsLastSibling();

            ScrollRect scrollRect = scrollGo.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Elastic;
            scrollRect.scrollSensitivity = 35f;

            GameObject viewport = CreateUIObject("Viewport", scrollGo.transform);
            StretchWithPadding(viewport.GetComponent<RectTransform>(), 0f, 0f);
            viewport.AddComponent<RectMask2D>();
            scrollRect.viewport = viewport.GetComponent<RectTransform>();

            GameObject contentGo = CreateUIObject("Content", viewport.transform);
            RectTransform contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.anchoredPosition = Vector2.zero;
            contentRt.sizeDelta = Vector2.zero;

            VerticalLayoutGroup vlg = contentGo.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 20f;
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            ContentSizeFitter csf = contentGo.AddComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scrollRect.content = contentRt;
            resultsListContainer = contentGo.transform;

            // WhatsApp-style Chronological Day Header Template (top-left pill)
            dateHeaderTemplate = CreateUIObject("ResultDateHeaderTemplate", contentGo.transform);
            dateHeaderTemplate.GetComponent<RectTransform>().sizeDelta = new Vector2(960f, 54f);

            GameObject datePill = CreateUIObject("DatePill", dateHeaderTemplate.transform);
            RectTransform dpRt = datePill.GetComponent<RectTransform>();
            dpRt.anchorMin = new Vector2(0f, 0.5f); dpRt.anchorMax = new Vector2(0f, 0.5f); dpRt.pivot = new Vector2(0f, 0.5f);
            dpRt.anchoredPosition = new Vector2(6f, 0f);
            dpRt.sizeDelta = new Vector2(210f, 48f);

            Image dpImg = datePill.AddComponent<Image>();
            ConfigureRoundPillImage(dpImg, sprites.pill, 48f);
            dpImg.color = new Color(0.84f, 0.93f, 0.92f, 0.95f);

            TMP_Text dpTxt = CreateTMPText("DateLabel", datePill.transform, "Oggi", 24, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            StretchWithPadding(dpTxt.rectTransform, 16f, 4f);
            dateHeaderTemplate.SetActive(false);

            // Template Card (no Shadow inside ScrollView for smooth 60fps scrolling on mobile)
            resultCardTemplate = CreateCard("ResultCardTemplate", contentGo.transform, sprites.card, ColorWhiteCard, new Vector2(960f, 230f), addShadow: false);

            GameObject headerRow = CreateUIObject("HeaderRow", resultCardTemplate.transform);
            RectTransform hrRt = headerRow.GetComponent<RectTransform>();
            hrRt.anchorMin = new Vector2(0f, 1f);
            hrRt.anchorMax = new Vector2(1f, 1f);
            hrRt.pivot = new Vector2(0.5f, 1f);
            hrRt.anchoredPosition = new Vector2(0f, -24f);
            hrRt.sizeDelta = new Vector2(-64f, 54f);

            TMP_Text cardExTxt = CreateTMPText("CardExerciseText", headerRow.transform, "Air Squat", 38, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Left);
            StretchWithPadding(cardExTxt.rectTransform, 0f, 0f);

            TMP_Text cardDateTxt = CreateTMPText("CardDateText", headerRow.transform, "17/12/2026 12:30", 26, FontStyles.Normal, ColorMutedText, TextAlignmentOptions.Right);
            StretchWithPadding(cardDateTxt.rectTransform, 0f, 0f);

            TMP_Text cardStatsTxt = CreateTMPText("CardStatsText", resultCardTemplate.transform, "Reps: 30  •  Serie: 3/3  •  Durata: 01:10", 28, FontStyles.Normal, ColorMutedText, TextAlignmentOptions.Left);
            RectTransform stRt = cardStatsTxt.rectTransform;
            stRt.anchorMin = new Vector2(0f, 0.5f);
            stRt.anchorMax = new Vector2(1f, 0.5f);
            stRt.pivot = new Vector2(0.5f, 0.5f);
            stRt.anchoredPosition = new Vector2(0f, -4f);
            stRt.sizeDelta = new Vector2(-64f, 48f);

            TMP_Text cardMatchTxt = CreateTMPText("CardMatchText", resultCardTemplate.transform, "Matching Medio: 86.5%  •  Correzioni: 2", 32, FontStyles.Bold, ColorTealAccent, TextAlignmentOptions.Left);
            RectTransform mtRt = cardMatchTxt.rectTransform;
            mtRt.anchorMin = new Vector2(0f, 0f);
            mtRt.anchorMax = new Vector2(1f, 0f);
            mtRt.pivot = new Vector2(0.5f, 0f);
            mtRt.anchoredPosition = new Vector2(0f, 24f);
            mtRt.sizeDelta = new Vector2(-64f, 50f);

            resultCardTemplate.SetActive(false);

            return panel;
        }

        private static TMP_Text CreateAggregateStatCol(string name, Transform parent, string caption, string defaultValue)
        {
            GameObject col = CreateUIObject(name, parent);
            VerticalLayoutGroup vlg = col.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 6f;
            vlg.childAlignment = TextAnchor.MiddleCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;

            TMP_Text val = CreateTMPText("Value", col.transform, defaultValue, 50, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            val.rectTransform.sizeDelta = new Vector2(280f, 64f);

            TMP_Text cap = CreateTMPText("Caption", col.transform, caption, 22, FontStyles.Bold, ColorMutedText, TextAlignmentOptions.Center);
            cap.rectTransform.sizeDelta = new Vector2(280f, 34f);

            return val;
        }

        #endregion

        #region Settings Panel

        private static GameObject BuildSettingsPanel(
            Transform parent,
            ThemeSprites sprites,
            out Toggle showCorrectionBannerToggle,
            out Toggle audioFeedbackToggle,
            out Toggle showGhostAvatarToggle,
            out Toggle showSkeletonToggle,
            out Toggle useFrontCameraToggle,
            out Slider ghostSpeedSlider,
            out TMP_Text ghostSpeedValueText,
            out Slider greenThresholdSlider,
            out TMP_Text greenThresholdValueText,
            out TMP_Text reminderFreqValueText,
            out Button reminderFreqMinusBtn,
            out Button reminderFreqPlusBtn,
            out Button backButton)
        {
            GameObject panel = CreateGradientBackdropPanel("SettingsPanel", parent);
            BuildSubScreenHeader(panel.transform, sprites, "Impostazioni", out backButton);

            // Scrollable Settings Card so all options breathe comfortably
            GameObject card = CreateCard("SettingsCard", panel.transform, sprites.card, ColorWhiteCard, new Vector2(940f, 1600f));
            RectTransform cardRt = card.GetComponent<RectTransform>();
            cardRt.anchorMin = Vector2.zero;
            cardRt.anchorMax = Vector2.one;
            cardRt.offsetMin = new Vector2(60f, 60f);
            cardRt.offsetMax = new Vector2(-60f, -220f);

            ScrollRect sr = card.AddComponent<ScrollRect>();
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Elastic;
            sr.scrollSensitivity = 35f;

            GameObject viewport = CreateUIObject("Viewport", card.transform);
            StretchWithPadding(viewport.GetComponent<RectTransform>(), 40f, 36f);
            viewport.AddComponent<RectMask2D>();
            sr.viewport = viewport.GetComponent<RectTransform>();

            GameObject listGo = CreateUIObject("SettingsList", viewport.transform);
            RectTransform listRt = listGo.GetComponent<RectTransform>();
            listRt.anchorMin = new Vector2(0f, 1f);
            listRt.anchorMax = new Vector2(1f, 1f);
            listRt.pivot = new Vector2(0.5f, 1f);
            listRt.anchoredPosition = Vector2.zero;
            listRt.sizeDelta = Vector2.zero;

            VerticalLayoutGroup vlg = listGo.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(0, 0, 10, 20);
            vlg.spacing = 24f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            ContentSizeFitter csf = listGo.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            sr.content = listRt;

            // Toggles
            showCorrectionBannerToggle = CreateToggleRow("Toggle_CorrectionBanner", listGo.transform, "Banner Correzioni Posturali", sprites);
            audioFeedbackToggle        = CreateToggleRow("Toggle_AudioFeedback",    listGo.transform, "Feedback Audio",              sprites);
            showGhostAvatarToggle      = CreateToggleRow("Toggle_GhostAvatar",      listGo.transform, "Mostra Ghost Avatar 3D",      sprites);
            showGhostAvatarToggle.isOn = true; // Live full-body mirror avatar enabled by default
            showSkeletonToggle         = CreateToggleRow("Toggle_Skeleton",         listGo.transform, "Mostra Scheletro 3D",         sprites);
            useFrontCameraToggle       = CreateToggleRow("Toggle_FrontCamera",      listGo.transform, "Usa Fotocamera Frontale",     sprites);

            // Sliders (uniform rounded cards)
            CreateSettingsSliderCard("Slider_GhostSpeed", listGo.transform, "Velocità Ghost Avatar", "1.0x", 5f, 15f, 10f, sprites, out ghostSpeedSlider, out ghostSpeedValueText);
            CreateSettingsSliderCard("Slider_GreenThreshold", listGo.transform, "Soglia Postura Ottimale", "80%", 55f, 95f, 80f, sprites, out greenThresholdSlider, out greenThresholdValueText);

            // Reminder Frequency Stepper
            CreateStepperRow("Settings_ReminderFreq", listGo.transform, "Frequenza Promemoria", "3 volte / sett", sprites, out reminderFreqMinusBtn, out reminderFreqValueText, out reminderFreqPlusBtn);

            return panel;
        }

        private static void CreateSettingsSliderCard(
            string name,
            Transform parent,
            string title,
            string defaultValText,
            float min,
            float max,
            float defaultVal,
            ThemeSprites sprites,
            out Slider slider,
            out TMP_Text valueText)
        {
            GameObject sliderCard = CreateCard(name, parent, sprites.card, new Color(0.94f, 0.98f, 0.97f, 1f), new Vector2(816f, 200f), addShadow: false);

            TMP_Text sliderLabel = CreateTMPText("Label", sliderCard.transform, title, 32, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.MidlineLeft);
            RectTransform slLabelRt = sliderLabel.rectTransform;
            slLabelRt.anchorMin = new Vector2(0f, 1f);
            slLabelRt.anchorMax = new Vector2(0.75f, 1f);
            slLabelRt.pivot = new Vector2(0f, 1f);
            slLabelRt.anchoredPosition = new Vector2(36f, -24f);
            slLabelRt.sizeDelta = new Vector2(-36f, 52f);

            valueText = CreateTMPText("ValueText", sliderCard.transform, defaultValText, 36, FontStyles.Bold, ColorTealAccent, TextAlignmentOptions.MidlineRight);
            RectTransform slValRt = valueText.rectTransform;
            slValRt.anchorMin = new Vector2(0.75f, 1f);
            slValRt.anchorMax = new Vector2(1f, 1f);
            slValRt.pivot = new Vector2(1f, 1f);
            slValRt.anchoredPosition = new Vector2(-36f, -24f);
            slValRt.sizeDelta = new Vector2(-36f, 52f);

            slider = CreateSlider($"{name}_Slider", sliderCard.transform, sprites, min, max, defaultVal);
            RectTransform sliderRt = slider.GetComponent<RectTransform>();
            sliderRt.anchorMin = new Vector2(0f, 0f);
            sliderRt.anchorMax = new Vector2(1f, 0f);
            sliderRt.pivot = new Vector2(0.5f, 0f);
            sliderRt.anchoredPosition = new Vector2(0f, 40f);
            sliderRt.sizeDelta = new Vector2(-72f, 60f);
        }

        #endregion

        #region Onboarding Panel (4 Steps: Gender -> Camera -> Notifications -> Body Areas)

        private static OnboardingManager BuildOnboardingPanel(Transform parent, ThemeSprites sprites)
        {
            GameObject root = CreateGradientBackdropPanel("OnboardingPanel", parent);
            OnboardingManager manager = root.AddComponent<OnboardingManager>();

            // Top Progress Bar & Back Button
            GameObject topNav = CreateUIObject("OnboardingTopNav", root.transform);
            RectTransform topRt = topNav.GetComponent<RectTransform>();
            topRt.anchorMin = new Vector2(0f, 1f);
            topRt.anchorMax = new Vector2(1f, 1f);
            topRt.pivot = new Vector2(0.5f, 1f);
            topRt.anchoredPosition = Vector2.zero;
            topRt.sizeDelta = new Vector2(0f, 170f);

            Button backBtn = CreateCircleIconButton("OnboardingBackBtn", topNav.transform, "<", 42, SoftPillStart, SoftPillEnd, ColorDarkText, sprites.circle, 82f);
            RectTransform backRt = backBtn.GetComponent<RectTransform>();
            backRt.anchorMin = new Vector2(0f, 0.5f);
            backRt.anchorMax = new Vector2(0f, 0.5f);
            backRt.pivot = new Vector2(0f, 0.5f);
            backRt.anchoredPosition = new Vector2(44f, 0f);

            GameObject progTrack = CreateUIObject("ProgressTrack", topNav.transform);
            RectTransform ptRt = progTrack.GetComponent<RectTransform>();
            ptRt.anchorMin = new Vector2(0.5f, 0.5f);
            ptRt.anchorMax = new Vector2(0.5f, 0.5f);
            ptRt.pivot = new Vector2(0.5f, 0.5f);
            ptRt.anchoredPosition = new Vector2(20f, 0f);
            ptRt.sizeDelta = new Vector2(680f, 16f);

            Image ptImg = progTrack.AddComponent<Image>();
            ConfigureRoundPillImage(ptImg, sprites.pill, 16f);
            ptImg.color = ColorTrackBg;
            progTrack.AddComponent<RectMask2D>();

            GameObject progFillGo = CreateUIObject("ProgressFill", progTrack.transform);
            StretchWithPadding(progFillGo.GetComponent<RectTransform>(), 0f, 0f);
            Image progressBarFill = progFillGo.AddComponent<Image>();
            ConfigureRoundPillImage(progressBarFill, sprites.pill, 16f);
            progressBarFill.color = MintEnd;

            // --- STEP 1: GENDER SELECTION ---
            GameObject genderStep = CreateFullStretchPanel("Step1_Gender", root.transform, new Color(0f, 0f, 0f, 0f));

            TMP_Text gTitle = CreateTMPText("Title", genderStep.transform, "Qual è il tuo genere?", 56, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            SetTopCenterRect(gTitle.rectTransform, -210f, 920f, 80f);

            TMP_Text gSub = CreateTMPText("Subtitle", genderStep.transform, "Così adattiamo il tuo avatar 3D (M / F)", 32, FontStyles.Normal, ColorMutedText, TextAlignmentOptions.Center);
            SetTopCenterRect(gSub.rectTransform, -305f, 880f, 54f);

            GameObject genderRow = CreateUIObject("GenderCardsRow", genderStep.transform);
            RectTransform gRowRt = genderRow.GetComponent<RectTransform>();
            gRowRt.anchorMin = new Vector2(0.5f, 0.5f);
            gRowRt.anchorMax = new Vector2(0.5f, 0.5f);
            gRowRt.pivot = new Vector2(0.5f, 0.5f);
            gRowRt.anchoredPosition = new Vector2(0f, 10f);
            gRowRt.sizeDelta = new Vector2(920f, 760f);

            HorizontalLayoutGroup gHlg = genderRow.AddComponent<HorizontalLayoutGroup>();
            gHlg.spacing = 36f;
            gHlg.childAlignment = TextAnchor.MiddleCenter;
            gHlg.childControlWidth = false;
            gHlg.childControlHeight = false;

            CreateGenderCard("MaleCard", genderRow.transform, "Uomo", "M", SkyStart, SkyEnd, sprites,
                out Button maleBtn, out Image maleBg, out Image maleAvatar, out TMP_Text maleLbl);

            CreateGenderCard("FemaleCard", genderRow.transform, "Donna", "F", new Color(0.98f, 0.60f, 0.72f, 1f), new Color(0.88f, 0.36f, 0.56f, 1f), sprites,
                out Button femaleBtn, out Image femaleBg, out Image femaleAvatar, out TMP_Text femaleLbl);

            Button genderContinueBtn = CreatePillButton("GenderContinueBtn", genderStep.transform, "Continua", 40, MintStart, MintEnd, Color.white, sprites.pill, new Vector2(540f, 130f));
            RectTransform gcRt = genderContinueBtn.GetComponent<RectTransform>();
            gcRt.anchorMin = new Vector2(0.5f, 0f);
            gcRt.anchorMax = new Vector2(0.5f, 0f);
            gcRt.pivot = new Vector2(0.5f, 0f);
            gcRt.anchoredPosition = new Vector2(0f, 110f);

            // --- STEP 2: MANDATORY CAMERA PERMISSION ---
            GameObject cameraStep = CreateFullStretchPanel("Step2_CameraPermission", root.transform, new Color(0f, 0f, 0f, 0f));

            TMP_Text cTitle = CreateTMPText("Title", cameraStep.transform, "Accesso alla Fotocamera", 54, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            SetTopCenterRect(cTitle.rectTransform, -210f, 940f, 78f);

            TMP_Text cSub = CreateTMPText("Subtitle", cameraStep.transform, "Obbligatoria per il tracciamento AR della postura.", 32, FontStyles.Normal, ColorMutedText, TextAlignmentOptions.Center);
            SetTopCenterRect(cSub.rectTransform, -305f, 880f, 54f);

            GameObject camCard = CreateCard("CameraPermissionCard", cameraStep.transform, sprites.card, ColorWhiteCard, new Vector2(840f, 520f));
            RectTransform camCardRt = camCard.GetComponent<RectTransform>();
            camCardRt.anchorMin = new Vector2(0.5f, 0.5f);
            camCardRt.anchorMax = new Vector2(0.5f, 0.5f);
            camCardRt.pivot = new Vector2(0.5f, 0.5f);
            camCardRt.anchoredPosition = new Vector2(0f, 40f);

            GameObject camIcon = CreateUIObject("CamIcon", camCard.transform);
            SetTopCenterRect(camIcon.GetComponent<RectTransform>(), -48f, 110f, 110f);
            Image camIconImg = camIcon.AddComponent<Image>();
            camIconImg.sprite = sprites.circle;
            camIconImg.color = Color.white;
            camIcon.AddComponent<UIGradient>().SetColors(MintStart, MintEnd, UIGradient.Direction.Diagonal);
            TMP_Text camIconTxt = CreateTMPText("Txt", camIcon.transform, "CAM", 32, FontStyles.Bold, Color.white, TextAlignmentOptions.Center);
            StretchWithPadding(camIconTxt.rectTransform, 0f, 0f);

            TMP_Text camPrompt = CreateTMPText("PromptText", camCard.transform, "Consentire a <b>Rehab TrA.I.ner</b> di accedere alla fotocamera?", 34, FontStyles.Normal, ColorDarkText, TextAlignmentOptions.Center);
            camPrompt.textWrappingMode = TextWrappingModes.Normal;
            SetTopCenterRect(camPrompt.rectTransform, -180f, 720f, 95f);

            TMP_Text camAllowPreview = CreateTMPText("AllowPreviewRow", camCard.transform, "→   Consenti", 36, FontStyles.Bold, ColorTealAccent, TextAlignmentOptions.Center);
            SetTopCenterRect(camAllowPreview.rectTransform, -305f, 720f, 76f);

            Button camDenyBtn = CreateFlatPillButton("DenyPreviewButton", camCard.transform, "Non consentire", 32, new Color(0.95f, 0.97f, 0.98f, 1f), ColorMutedText, sprites.pill, new Vector2(540f, 76f));
            RectTransform cdBtnRt = camDenyBtn.GetComponent<RectTransform>();
            cdBtnRt.anchorMin = new Vector2(0.5f, 0f);
            cdBtnRt.anchorMax = new Vector2(0.5f, 0f);
            cdBtnRt.pivot = new Vector2(0.5f, 0f);
            cdBtnRt.anchoredPosition = new Vector2(0f, 36f);

            TMP_Text camStatusTxt = CreateTMPText("CameraStatusText", cameraStep.transform, string.Empty, 30, FontStyles.Bold, CoralEnd, TextAlignmentOptions.Center);
            camStatusTxt.textWrappingMode = TextWrappingModes.Normal;
            RectTransform csRt = camStatusTxt.rectTransform;
            csRt.anchorMin = new Vector2(0.5f, 0f);
            csRt.anchorMax = new Vector2(0.5f, 0f);
            csRt.pivot = new Vector2(0.5f, 0f);
            csRt.anchoredPosition = new Vector2(0f, 280f);
            csRt.sizeDelta = new Vector2(860f, 90f);

            Button camAllowBtn = CreatePillButton("CameraAllowButton", cameraStep.transform, "Consenti Fotocamera", 36, MintStart, MintEnd, Color.white, sprites.pill, new Vector2(540f, 130f));
            RectTransform caRt = camAllowBtn.GetComponent<RectTransform>();
            caRt.anchorMin = new Vector2(0.5f, 0f);
            caRt.anchorMax = new Vector2(0.5f, 0f);
            caRt.pivot = new Vector2(0.5f, 0f);
            caRt.anchoredPosition = new Vector2(0f, 110f);

            // --- STEP 3: NOTIFICATIONS & FREQUENCY ---
            GameObject notifStep = CreateFullStretchPanel("Step3_Notifications", root.transform, new Color(0f, 0f, 0f, 0f));

            TMP_Text nTitle = CreateTMPText("Title", notifStep.transform, "Ti ricorderemo di allenarti", 52, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            SetTopCenterRect(nTitle.rectTransform, -200f, 940f, 74f);

            TMP_Text nSub = CreateTMPText("Subtitle", notifStep.transform, "Così la riabilitazione diventa un'abitudine.", 32, FontStyles.Normal, ColorMutedText, TextAlignmentOptions.Center);
            SetTopCenterRect(nSub.rectTransform, -290f, 880f, 52f);

            // Preview card (Lyfta style)
            GameObject notifCard = CreateCard("NotificationPreviewCard", notifStep.transform, sprites.card, ColorWhiteCard, new Vector2(840f, 390f));
            SetTopCenterRect(notifCard.GetComponent<RectTransform>(), -390f, 840f, 390f);

            GameObject bellIcon = CreateUIObject("BellIcon", notifCard.transform);
            SetTopCenterRect(bellIcon.GetComponent<RectTransform>(), -34f, 96f, 96f);
            Image bellImg = bellIcon.AddComponent<Image>();
            bellImg.sprite = sprites.circle;
            bellImg.color = Color.white;
            bellIcon.AddComponent<UIGradient>().SetColors(SkyStart, SkyEnd, UIGradient.Direction.Diagonal);
            TMP_Text bellTxt = CreateTMPText("Txt", bellIcon.transform, "!", 50, FontStyles.Bold, Color.white, TextAlignmentOptions.Center);
            StretchWithPadding(bellTxt.rectTransform, 0f, 0f);

            TMP_Text notifPrompt = CreateTMPText("PromptText", notifCard.transform, "Consentire a <b>Rehab TrA.I.ner</b> di inviarti notifiche?", 32, FontStyles.Normal, ColorDarkText, TextAlignmentOptions.Center);
            notifPrompt.textWrappingMode = TextWrappingModes.Normal;
            SetTopCenterRect(notifPrompt.rectTransform, -148f, 740f, 88f);

            TMP_Text notifAllowPreview = CreateTMPText("AllowRow", notifCard.transform, "→   Consenti", 34, FontStyles.Bold, SkyEnd, TextAlignmentOptions.Center);
            SetTopCenterRect(notifAllowPreview.rectTransform, -250f, 700f, 54f);

            TMP_Text notifDenyPreview = CreateTMPText("DenyRow", notifCard.transform, "Non consentire", 30, FontStyles.Normal, ColorMutedText, TextAlignmentOptions.Center);
            SetTopCenterRect(notifDenyPreview.rectTransform, -314f, 700f, 48f);

            // Frequency selector
            TMP_Text freqHeader = CreateTMPText("FrequencyLabel", notifStep.transform, "Quante volte a settimana?", 34, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            SetTopCenterRect(freqHeader.rectTransform, -830f, 840f, 52f);

            GameObject freqGrid = CreateUIObject("FrequencyChips", notifStep.transform);
            SetTopCenterRect(freqGrid.GetComponent<RectTransform>(), -905f, 860f, 220f);
            GridLayoutGroup freqGl = freqGrid.AddComponent<GridLayoutGroup>();
            freqGl.cellSize = new Vector2(410f, 96f);
            freqGl.spacing = new Vector2(28f, 24f);
            freqGl.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            freqGl.constraintCount = 2;
            freqGl.childAlignment = TextAnchor.MiddleCenter;

            NotificationFrequency[] freqValues =
            {
                NotificationFrequency.TwoPerWeek,
                NotificationFrequency.ThreePerWeek,
                NotificationFrequency.FourPerWeek,
                NotificationFrequency.Custom
            };
            string[] freqLabels = { "2 volte / sett", "3 volte / sett", "4 volte / sett", "Personalizzato" };

            Button[] freqBtns = new Button[4];
            Image[] freqBgs = new Image[4];
            TMP_Text[] freqTxts = new TMP_Text[4];

            for (int i = 0; i < 4; i++)
            {
                Button fBtn = CreateFlatPillButton($"Freq_{freqValues[i]}", freqGrid.transform, freqLabels[i], 30, new Color(0.91f, 0.95f, 0.97f, 1f), ColorDarkText, sprites.pill, new Vector2(410f, 96f));
                freqBtns[i] = fBtn;
                freqBgs[i] = fBtn.GetComponent<Image>();
                freqTxts[i] = fBtn.GetComponentInChildren<TMP_Text>();
            }

            // Custom frequency stepper row
            GameObject customFreqRow = CreateCard("CustomFrequencyRow", notifStep.transform, sprites.card, ColorWhiteCard, new Vector2(720f, 118f));
            SetTopCenterRect(customFreqRow.GetComponent<RectTransform>(), -1165f, 720f, 118f);

            Button cfMinus = CreateCircleIconButton("CustomFreqMinus", customFreqRow.transform, "−", 44, SoftPillStart, SoftPillEnd, ColorDarkText, sprites.circle, 78f);
            RectTransform cfmRt = cfMinus.GetComponent<RectTransform>();
            cfmRt.anchorMin = new Vector2(0f, 0.5f); cfmRt.anchorMax = new Vector2(0f, 0.5f); cfmRt.pivot = new Vector2(0f, 0.5f);
            cfmRt.anchoredPosition = new Vector2(28f, 0f);

            TMP_Text cfValTxt = CreateTMPText("CustomFreqValue", customFreqRow.transform, "3 volte / settimana", 34, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            StretchWithPadding(cfValTxt.rectTransform, 120f, 10f);

            Button cfPlus = CreateCircleIconButton("CustomFreqPlus", customFreqRow.transform, "+", 44, MintStart, MintEnd, Color.white, sprites.circle, 78f);
            RectTransform cfpRt = cfPlus.GetComponent<RectTransform>();
            cfpRt.anchorMin = new Vector2(1f, 0.5f); cfpRt.anchorMax = new Vector2(1f, 0.5f); cfpRt.pivot = new Vector2(1f, 0.5f);
            cfpRt.anchoredPosition = new Vector2(-28f, 0f);
            customFreqRow.SetActive(false);

            Button notifAllowBtn = CreatePillButton("NotificationsAllowBtn", notifStep.transform, "Ricordami di allenarmi", 36, MintStart, MintEnd, Color.white, sprites.pill, new Vector2(540f, 130f));
            RectTransform naRt = notifAllowBtn.GetComponent<RectTransform>();
            naRt.anchorMin = new Vector2(0.5f, 0f); naRt.anchorMax = new Vector2(0.5f, 0f); naRt.pivot = new Vector2(0.5f, 0f);
            naRt.anchoredPosition = new Vector2(0f, 160f);

            Button notifSkipBtn = CreateFlatPillButton("NotificationsSkipBtn", notifStep.transform, "Salta per ora", 30, new Color(0f, 0f, 0f, 0f), ColorMutedText, sprites.pill, new Vector2(420f, 70f));
            RectTransform nsRt = notifSkipBtn.GetComponent<RectTransform>();
            nsRt.anchorMin = new Vector2(0.5f, 0f); nsRt.anchorMax = new Vector2(0.5f, 0f); nsRt.pivot = new Vector2(0.5f, 0f);
            nsRt.anchoredPosition = new Vector2(0f, 70f);

            // --- STEP 4: BODY AREAS / REHAB FOCUS ---
            GameObject bodyStep = CreateFullStretchPanel("Step4_BodyAreas", root.transform, new Color(0f, 0f, 0f, 0f));

            TMP_Text bTitle = CreateTMPText("Title", bodyStep.transform, "Su cosa vuoi concentrarti?", 52, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            SetTopCenterRect(bTitle.rectTransform, -200f, 940f, 74f);

            TMP_Text bSub = CreateTMPText("Subtitle", bodyStep.transform, "Seleziona le aree da riabilitare o proteggere.\nPuoi cambiarle in qualsiasi momento.", 30, FontStyles.Normal, ColorMutedText, TextAlignmentOptions.Center);
            bSub.textWrappingMode = TextWrappingModes.Normal;
            SetTopCenterRect(bSub.rectTransform, -288f, 880f, 90f);

            GameObject chipsGrid = CreateUIObject("BodyAreaChipsGrid", bodyStep.transform);
            SetTopCenterRect(chipsGrid.GetComponent<RectTransform>(), -415f, 920f, 440f);
            GridLayoutGroup chipGl = chipsGrid.AddComponent<GridLayoutGroup>();
            chipGl.cellSize = new Vector2(436f, 96f);
            chipGl.spacing = new Vector2(28f, 22f);
            chipGl.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            chipGl.constraintCount = 2;
            chipGl.childAlignment = TextAnchor.UpperCenter;

            BodyArea[] allAreas =
            {
                BodyArea.Chest, BodyArea.Back,
                BodyArea.Arms, BodyArea.Shoulders,
                BodyArea.Abs, BodyArea.Legs,
                BodyArea.Glutes, BodyArea.FullBody
            };

            Button[] areaBtns = new Button[allAreas.Length];
            Image[] areaBgs = new Image[allAreas.Length];
            TMP_Text[] areaTxts = new TMP_Text[allAreas.Length];

            for (int i = 0; i < allAreas.Length; i++)
            {
                string label = UserProfileStore.GetBodyAreaDisplayName(allAreas[i]);
                Button cBtn = CreateFlatPillButton($"Chip_{allAreas[i]}", chipsGrid.transform, label, 32, new Color(0.91f, 0.95f, 0.97f, 1f), ColorDarkText, sprites.pill, new Vector2(436f, 96f));
                areaBtns[i] = cBtn;
                areaBgs[i] = cBtn.GetComponent<Image>();
                areaTxts[i] = cBtn.GetComponentInChildren<TMP_Text>();
            }

            // Body Rehab Summary Card
            GameObject bodySummaryCard = CreateCard("BodySummaryCard", bodyStep.transform, sprites.card, ColorWhiteCard, new Vector2(900f, 270f));
            SetTopCenterRect(bodySummaryCard.GetComponent<RectTransform>(), -910f, 900f, 270f);

            TMP_Text bsHeader = CreateTMPText("SummaryHeader", bodySummaryCard.transform, "Piano Riabilitativo Personalizzato", 32, FontStyles.Bold, ColorTealAccent, TextAlignmentOptions.Center);
            SetTopCenterRect(bsHeader.rectTransform, -32f, 820f, 48f);

            TMP_Text bodySummaryText = CreateTMPText("BodyAreasSummaryText", bodySummaryCard.transform, "Nessuna area selezionata.", 30, FontStyles.Normal, ColorDarkText, TextAlignmentOptions.Center);
            bodySummaryText.textWrappingMode = TextWrappingModes.Normal;
            StretchWithPadding(bodySummaryText.rectTransform, 44f, 86f);

            Button bodyContinueBtn = CreatePillButton("BodyAreasContinueBtn", bodyStep.transform, "Continua", 40, MintStart, MintEnd, Color.white, sprites.pill, new Vector2(540f, 130f));
            RectTransform bcRt = bodyContinueBtn.GetComponent<RectTransform>();
            bcRt.anchorMin = new Vector2(0.5f, 0f); bcRt.anchorMax = new Vector2(0.5f, 0f); bcRt.pivot = new Vector2(0.5f, 0f);
            bcRt.anchoredPosition = new Vector2(0f, 110f);

            // Wire OnboardingManager Inspector references
            SerializedObject obSo = new SerializedObject(manager);
            obSo.FindProperty("onboardingRoot").objectReferenceValue = root;
            obSo.FindProperty("backButton").objectReferenceValue = backBtn;
            obSo.FindProperty("progressBarFill").objectReferenceValue = progressBarFill;

            obSo.FindProperty("genderStepPanel").objectReferenceValue = genderStep;
            obSo.FindProperty("maleCardButton").objectReferenceValue = maleBtn;
            obSo.FindProperty("maleCardBackground").objectReferenceValue = maleBg;
            obSo.FindProperty("maleAvatarImage").objectReferenceValue = maleAvatar;
            obSo.FindProperty("maleLabel").objectReferenceValue = maleLbl;
            obSo.FindProperty("femaleCardButton").objectReferenceValue = femaleBtn;
            obSo.FindProperty("femaleCardBackground").objectReferenceValue = femaleBg;
            obSo.FindProperty("femaleAvatarImage").objectReferenceValue = femaleAvatar;
            obSo.FindProperty("femaleLabel").objectReferenceValue = femaleLbl;
            obSo.FindProperty("genderContinueButton").objectReferenceValue = genderContinueBtn;

            obSo.FindProperty("cameraStepPanel").objectReferenceValue = cameraStep;
            obSo.FindProperty("cameraAllowButton").objectReferenceValue = camAllowBtn;
            obSo.FindProperty("cameraDenyPreviewButton").objectReferenceValue = camDenyBtn;
            obSo.FindProperty("cameraStatusText").objectReferenceValue = camStatusTxt;

            obSo.FindProperty("notificationsStepPanel").objectReferenceValue = notifStep;
            SerializedProperty freqArr = obSo.FindProperty("frequencyButtons");
            freqArr.arraySize = freqValues.Length;
            for (int i = 0; i < freqValues.Length; i++)
            {
                SerializedProperty el = freqArr.GetArrayElementAtIndex(i);
                el.FindPropertyRelative("frequency").intValue = (int)freqValues[i];
                el.FindPropertyRelative("button").objectReferenceValue = freqBtns[i];
                el.FindPropertyRelative("background").objectReferenceValue = freqBgs[i];
                el.FindPropertyRelative("label").objectReferenceValue = freqTxts[i];
            }
            obSo.FindProperty("customFrequencyRow").objectReferenceValue = customFreqRow;
            obSo.FindProperty("customFreqMinusButton").objectReferenceValue = cfMinus;
            obSo.FindProperty("customFreqPlusButton").objectReferenceValue = cfPlus;
            obSo.FindProperty("customFreqValueText").objectReferenceValue = cfValTxt;
            obSo.FindProperty("notificationsAllowButton").objectReferenceValue = notifAllowBtn;
            obSo.FindProperty("notificationsSkipButton").objectReferenceValue = notifSkipBtn;

            obSo.FindProperty("bodyAreasStepPanel").objectReferenceValue = bodyStep;
            SerializedProperty chipArr = obSo.FindProperty("bodyAreaChips");
            chipArr.arraySize = allAreas.Length;
            for (int i = 0; i < allAreas.Length; i++)
            {
                SerializedProperty el = chipArr.GetArrayElementAtIndex(i);
                el.FindPropertyRelative("area").enumValueIndex = (int)allAreas[i];
                el.FindPropertyRelative("button").objectReferenceValue = areaBtns[i];
                el.FindPropertyRelative("background").objectReferenceValue = areaBgs[i];
                el.FindPropertyRelative("label").objectReferenceValue = areaTxts[i];
            }
            obSo.FindProperty("bodyAreasSummaryText").objectReferenceValue = bodySummaryText;
            obSo.FindProperty("bodyAreasContinueButton").objectReferenceValue = bodyContinueBtn;
            obSo.ApplyModifiedPropertiesWithoutUndo();

            return manager;
        }

        private static void CreateGenderCard(
            string name,
            Transform parent,
            string labelText,
            string badgeLetter,
            Color gradStart,
            Color gradEnd,
            ThemeSprites sprites,
            out Button cardButton,
            out Image cardBg,
            out Image avatarImg,
            out TMP_Text label)
        {
            GameObject card = CreateCard(name, parent, sprites.card, ColorWhiteCard, new Vector2(430f, 700f));
            cardBg = card.GetComponent<Image>();

            cardButton = card.AddComponent<Button>();
            cardButton.targetGraphic = cardBg;
            ConfigureButtonTint(cardButton);

            // Large Circular Avatar Placeholder (can be replaced with M/F artwork Sprite in Inspector)
            GameObject avatarGo = CreateUIObject("AvatarVisual", card.transform);
            SetTopCenterRect(avatarGo.GetComponent<RectTransform>(), -110f, 300f, 300f);
            avatarImg = avatarGo.AddComponent<Image>();
            avatarImg.sprite = sprites.circle;
            avatarImg.color = Color.white;
            avatarGo.AddComponent<UIGradient>().SetColors(gradStart, gradEnd, UIGradient.Direction.Diagonal);
            AddSoftShadow(avatarGo);

            TMP_Text letter = CreateTMPText("Letter", avatarGo.transform, badgeLetter, 130, FontStyles.Bold, Color.white, TextAlignmentOptions.Center);
            StretchWithPadding(letter.rectTransform, 0f, 0f);

            label = CreateTMPText("GenderLabel", card.transform, labelText, 44, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            RectTransform lblRt = label.rectTransform;
            lblRt.anchorMin = new Vector2(0.5f, 0f);
            lblRt.anchorMax = new Vector2(0.5f, 0f);
            lblRt.pivot = new Vector2(0.5f, 0f);
            lblRt.anchoredPosition = new Vector2(0f, 95f);
            lblRt.sizeDelta = new Vector2(360f, 70f);
        }

        #endregion

        #region Inspector Wiring

        private static void AssignManagerReferences(
            WorkoutUIManager uiManager, OnboardingManager onboardingManager, UIAnimationFX animationFX,
            GameObject homePanel, GameObject exerciseSelectPanel, GameObject exerciseSetupPanel,
            GameObject circuitStepPanel, GameObject circuitConfigPanel, GameObject savedCircuitsPanel, GameObject profilePanel,
            GameObject resultsPanel, GameObject settingsPanel, GameObject workoutPanel, GameObject summaryPanel,
            TMP_Text homeWeeklyGoalText, Image homeWeeklyGoalBarFill, TMP_Text homeStreakText,
            Button homeChooseExerciseBtn, Button homeResultsBtn, Button homeProfileBtn, Button homeSettingsBtn,
            Button[] exerciseButtons, Image[] exerciseButtonBgs, GameObject[] exerciseStarIcons,
            Button openCircuitSetupBtn, Button openSavedCircuitsBtn,
            Button exerciseConfirmBtn, TMP_Text exerciseConfirmBtnText, Button exerciseSelectBackBtn,
            TMP_Text setupExerciseTitleText,
            TMP_Text setupRepsValueText, Button setupRepsMinusBtn, Button setupRepsPlusBtn,
            TMP_Text setupSetsValueText, Button setupSetsMinusBtn, Button setupSetsPlusBtn,
            TMP_Text setupRestValueText, Button setupRestMinusBtn, Button setupRestPlusBtn,
            Button setupStartBtn, Button setupBackBtn,
            TMP_Text circuitStepTitleText, TMP_Text circuitAddedListText,
            Button[] circuitChipBtns, Image[] circuitChipBgs, TMP_Text[] circuitChipLbls,
            TMP_Text circuitStepRepsValText, Button circuitStepRepsMinusBtn, Button circuitStepRepsPlusBtn,
            Button circuitNextExerciseBtn, Button circuitFinishComposeBtn, Button circuitStepBackBtn,
            TMP_Text circuitConfigSummaryText,
            TMP_Text circuitRoundsValText, Button circuitRoundsMinusBtn, Button circuitRoundsPlusBtn,
            TMP_Text circuitExRestValText, Button circuitExRestMinusBtn, Button circuitExRestPlusBtn,
            TMP_Text circuitRoundRestValText, Button circuitRoundRestMinusBtn, Button circuitRoundRestPlusBtn,
            Button openSaveCircuitModalBtn, TMP_Text circuitSaveFeedbackText,
            GameObject saveCircuitModal, TMP_InputField saveCircuitNameInput, Button saveCircuitConfirmBtn, Button saveCircuitCancelBtn,
            Button circuitStartBtn, Button circuitConfigBackBtn,
            Transform savedCircuitsListContainer, GameObject savedCircuitCardTemplate, GameObject savedCircuitsEmptyState, Button savedCircuitsBackBtn,
            TMP_Text profileGenderText, TMP_Text profileGoalText, TMP_Text profileAreasText, TMP_Text profileLastPainText, Button profileEditBtn, Button profileBackBtn,
            TMP_Text exerciseTitleText, TMP_Text timerText, Button helpButton, ExerciseGuideModal guideModal,
            Image repCardBackground, TMP_Text setCounterText, TMP_Text repCountText, Image matchBarFill, TMP_Text matchPercentText,
            GameObject correctionBanner, Image correctionBannerBg, TMP_Text correctionMessageText, Button endWorkoutButton, Button rotateAvatarButton,
            GameObject readyOverlay, Button startCountdownBtn, TMP_Text readySummaryText,
            GameObject countdownOverlay, TMP_Text countdownNumberText, TMP_Text countdownLabelText,
            GameObject restOverlay, TMP_Text restTimerText, TMP_Text restNextSetText, Button skipRestBtn,
            TMP_Text summaryExerciseText, TMP_Text summaryRepsText, TMP_Text summaryDurationText, TMP_Text summaryAvgMatchText, TMP_Text summaryErrorsText,
            Slider summaryPainSlider, TMP_Text summaryPainValueText, Button retryButton, Button backToMenuButton,
            TMP_Text resultsTotalSessionsText, TMP_Text resultsTotalRepsText, TMP_Text resultsGlobalAvgMatchText,
            Button resultsAllFilterBtn, Image resultsAllFilterBg, TMP_Text resultsAllFilterLbl, TMP_Dropdown resultsExerciseDropdown,
            Transform resultsListContainer, GameObject resultDateHeaderTemplate, GameObject resultCardTemplate, GameObject resultsEmptyState, Button resultsBackBtn,
            Toggle showCorrectionBannerToggle, Toggle audioFeedbackToggle, Toggle showGhostAvatarToggle,
            Toggle showSkeletonToggle, Toggle useFrontCameraToggle, Slider ghostSpeedSlider, TMP_Text ghostSpeedValueText,
            Slider greenThresholdSlider, TMP_Text greenThresholdValueText,
            TMP_Text reminderFreqValueText, Button reminderFreqMinusBtn, Button reminderFreqPlusBtn, Button settingsBackBtn)
        {
            SerializedObject so = new SerializedObject(uiManager);

            so.FindProperty("onboardingManager").objectReferenceValue = onboardingManager;
            so.FindProperty("animationFX").objectReferenceValue = animationFX;

            so.FindProperty("homePanel").objectReferenceValue = homePanel;
            so.FindProperty("exerciseSelectPanel").objectReferenceValue = exerciseSelectPanel;
            so.FindProperty("exerciseSetupPanel").objectReferenceValue = exerciseSetupPanel;
            so.FindProperty("circuitStepPanel").objectReferenceValue = circuitStepPanel;
            so.FindProperty("circuitConfigPanel").objectReferenceValue = circuitConfigPanel;
            so.FindProperty("savedCircuitsPanel").objectReferenceValue = savedCircuitsPanel;
            so.FindProperty("profilePanel").objectReferenceValue = profilePanel;
            so.FindProperty("resultsPanel").objectReferenceValue = resultsPanel;
            so.FindProperty("settingsPanel").objectReferenceValue = settingsPanel;
            so.FindProperty("workoutPanel").objectReferenceValue = workoutPanel;
            so.FindProperty("summaryPanel").objectReferenceValue = summaryPanel;

            so.FindProperty("homeWeeklyGoalText").objectReferenceValue = homeWeeklyGoalText;
            so.FindProperty("homeWeeklyGoalBarFill").objectReferenceValue = homeWeeklyGoalBarFill;
            so.FindProperty("homeStreakText").objectReferenceValue = homeStreakText;
            so.FindProperty("homeChooseExerciseButton").objectReferenceValue = homeChooseExerciseBtn;
            so.FindProperty("homeResultsButton").objectReferenceValue = homeResultsBtn;
            so.FindProperty("homeProfileButton").objectReferenceValue = homeProfileBtn;
            so.FindProperty("homeSettingsButton").objectReferenceValue = homeSettingsBtn;

            SerializedProperty buttonsProp = so.FindProperty("exerciseButtons");
            buttonsProp.arraySize = SupportedExercises.Length;
            for (int i = 0; i < SupportedExercises.Length; i++)
            {
                SerializedProperty element = buttonsProp.GetArrayElementAtIndex(i);
                element.FindPropertyRelative("exercise").enumValueIndex = (int)SupportedExercises[i];
                element.FindPropertyRelative("button").objectReferenceValue = exerciseButtons[i];
                element.FindPropertyRelative("background").objectReferenceValue = exerciseButtonBgs[i];
                element.FindPropertyRelative("recommendedStarIcon").objectReferenceValue = exerciseStarIcons[i];
            }
            so.FindProperty("openCircuitSetupButton").objectReferenceValue = openCircuitSetupBtn;
            so.FindProperty("openSavedCircuitsButton").objectReferenceValue = openSavedCircuitsBtn;
            so.FindProperty("exerciseConfirmButton").objectReferenceValue = exerciseConfirmBtn;
            so.FindProperty("exerciseConfirmButtonText").objectReferenceValue = exerciseConfirmBtnText;
            so.FindProperty("exerciseSelectBackButton").objectReferenceValue = exerciseSelectBackBtn;

            so.FindProperty("setupExerciseTitleText").objectReferenceValue = setupExerciseTitleText;
            so.FindProperty("setupRepsValueText").objectReferenceValue = setupRepsValueText;
            so.FindProperty("setupRepsMinusButton").objectReferenceValue = setupRepsMinusBtn;
            so.FindProperty("setupRepsPlusButton").objectReferenceValue = setupRepsPlusBtn;
            so.FindProperty("setupSetsValueText").objectReferenceValue = setupSetsValueText;
            so.FindProperty("setupSetsMinusButton").objectReferenceValue = setupSetsMinusBtn;
            so.FindProperty("setupSetsPlusButton").objectReferenceValue = setupSetsPlusBtn;
            so.FindProperty("setupRestValueText").objectReferenceValue = setupRestValueText;
            so.FindProperty("setupRestMinusButton").objectReferenceValue = setupRestMinusBtn;
            so.FindProperty("setupRestPlusButton").objectReferenceValue = setupRestPlusBtn;
            so.FindProperty("setupStartButton").objectReferenceValue = setupStartBtn;
            so.FindProperty("setupBackButton").objectReferenceValue = setupBackBtn;

            so.FindProperty("circuitStepTitleText").objectReferenceValue = circuitStepTitleText;
            so.FindProperty("circuitAddedListText").objectReferenceValue = circuitAddedListText;
            SerializedProperty circuitProp = so.FindProperty("circuitExerciseChips");
            circuitProp.arraySize = SupportedExercises.Length;
            for (int i = 0; i < SupportedExercises.Length; i++)
            {
                SerializedProperty el = circuitProp.GetArrayElementAtIndex(i);
                el.FindPropertyRelative("exercise").enumValueIndex = (int)SupportedExercises[i];
                el.FindPropertyRelative("button").objectReferenceValue = circuitChipBtns[i];
                el.FindPropertyRelative("background").objectReferenceValue = circuitChipBgs[i];
                el.FindPropertyRelative("label").objectReferenceValue = circuitChipLbls[i];
            }
            so.FindProperty("circuitStepRepsValueText").objectReferenceValue = circuitStepRepsValText;
            so.FindProperty("circuitStepRepsMinusButton").objectReferenceValue = circuitStepRepsMinusBtn;
            so.FindProperty("circuitStepRepsPlusButton").objectReferenceValue = circuitStepRepsPlusBtn;
            so.FindProperty("circuitNextExerciseButton").objectReferenceValue = circuitNextExerciseBtn;
            so.FindProperty("circuitFinishComposeButton").objectReferenceValue = circuitFinishComposeBtn;
            so.FindProperty("circuitStepBackButton").objectReferenceValue = circuitStepBackBtn;

            so.FindProperty("circuitConfigSummaryText").objectReferenceValue = circuitConfigSummaryText;
            so.FindProperty("circuitRoundsValueText").objectReferenceValue = circuitRoundsValText;
            so.FindProperty("circuitRoundsMinusButton").objectReferenceValue = circuitRoundsMinusBtn;
            so.FindProperty("circuitRoundsPlusButton").objectReferenceValue = circuitRoundsPlusBtn;
            so.FindProperty("circuitExRestValueText").objectReferenceValue = circuitExRestValText;
            so.FindProperty("circuitExRestMinusButton").objectReferenceValue = circuitExRestMinusBtn;
            so.FindProperty("circuitExRestPlusButton").objectReferenceValue = circuitExRestPlusBtn;
            so.FindProperty("circuitRoundRestValueText").objectReferenceValue = circuitRoundRestValText;
            so.FindProperty("circuitRoundRestMinusButton").objectReferenceValue = circuitRoundRestMinusBtn;
            so.FindProperty("circuitRoundRestPlusButton").objectReferenceValue = circuitRoundRestPlusBtn;
            so.FindProperty("openSaveCircuitModalButton").objectReferenceValue = openSaveCircuitModalBtn;
            so.FindProperty("circuitSaveFeedbackText").objectReferenceValue = circuitSaveFeedbackText;
            so.FindProperty("saveCircuitModal").objectReferenceValue = saveCircuitModal;
            so.FindProperty("saveCircuitNameInput").objectReferenceValue = saveCircuitNameInput;
            so.FindProperty("saveCircuitConfirmButton").objectReferenceValue = saveCircuitConfirmBtn;
            so.FindProperty("saveCircuitCancelButton").objectReferenceValue = saveCircuitCancelBtn;
            so.FindProperty("circuitStartButton").objectReferenceValue = circuitStartBtn;
            so.FindProperty("circuitConfigBackButton").objectReferenceValue = circuitConfigBackBtn;

            so.FindProperty("savedCircuitsListContainer").objectReferenceValue = savedCircuitsListContainer;
            so.FindProperty("savedCircuitCardTemplate").objectReferenceValue = savedCircuitCardTemplate;
            so.FindProperty("savedCircuitsEmptyState").objectReferenceValue = savedCircuitsEmptyState;
            so.FindProperty("savedCircuitsBackButton").objectReferenceValue = savedCircuitsBackBtn;

            so.FindProperty("profileGenderText").objectReferenceValue = profileGenderText;
            so.FindProperty("profileGoalText").objectReferenceValue = profileGoalText;
            so.FindProperty("profileAreasText").objectReferenceValue = profileAreasText;
            so.FindProperty("profileLastPainText").objectReferenceValue = profileLastPainText;
            so.FindProperty("profileEditButton").objectReferenceValue = profileEditBtn;
            so.FindProperty("profileBackButton").objectReferenceValue = profileBackBtn;

            so.FindProperty("exerciseTitleText").objectReferenceValue = exerciseTitleText;
            so.FindProperty("timerText").objectReferenceValue = timerText;
            so.FindProperty("helpButton").objectReferenceValue = helpButton;
            so.FindProperty("guideModal").objectReferenceValue = guideModal;
            so.FindProperty("repCounterCardBackground").objectReferenceValue = repCardBackground;
            so.FindProperty("setCounterText").objectReferenceValue = setCounterText;
            so.FindProperty("repCountText").objectReferenceValue = repCountText;
            so.FindProperty("matchBarFill").objectReferenceValue = matchBarFill;
            so.FindProperty("matchPercentText").objectReferenceValue = matchPercentText;
            so.FindProperty("correctionBanner").objectReferenceValue = correctionBanner;
            so.FindProperty("correctionBannerBackground").objectReferenceValue = correctionBannerBg;
            so.FindProperty("correctionMessageText").objectReferenceValue = correctionMessageText;
            so.FindProperty("endWorkoutButton").objectReferenceValue = endWorkoutButton;
            so.FindProperty("rotateAvatarButton").objectReferenceValue = rotateAvatarButton;

            so.FindProperty("readyOverlay").objectReferenceValue = readyOverlay;
            so.FindProperty("startCountdownButton").objectReferenceValue = startCountdownBtn;
            so.FindProperty("readySummaryText").objectReferenceValue = readySummaryText;
            so.FindProperty("countdownOverlay").objectReferenceValue = countdownOverlay;
            so.FindProperty("countdownNumberText").objectReferenceValue = countdownNumberText;
            so.FindProperty("countdownLabelText").objectReferenceValue = countdownLabelText;
            so.FindProperty("restOverlay").objectReferenceValue = restOverlay;
            so.FindProperty("restTimerText").objectReferenceValue = restTimerText;
            so.FindProperty("restNextSetText").objectReferenceValue = restNextSetText;
            so.FindProperty("skipRestButton").objectReferenceValue = skipRestBtn;

            so.FindProperty("summaryExerciseText").objectReferenceValue = summaryExerciseText;
            so.FindProperty("summaryRepsText").objectReferenceValue = summaryRepsText;
            so.FindProperty("summaryDurationText").objectReferenceValue = summaryDurationText;
            so.FindProperty("summaryAvgMatchText").objectReferenceValue = summaryAvgMatchText;
            so.FindProperty("summaryErrorsText").objectReferenceValue = summaryErrorsText;
            so.FindProperty("summaryPainSlider").objectReferenceValue = summaryPainSlider;
            so.FindProperty("summaryPainValueText").objectReferenceValue = summaryPainValueText;
            so.FindProperty("retryButton").objectReferenceValue = retryButton;
            so.FindProperty("backToMenuButton").objectReferenceValue = backToMenuButton;

            so.FindProperty("resultsTotalSessionsText").objectReferenceValue = resultsTotalSessionsText;
            so.FindProperty("resultsTotalRepsText").objectReferenceValue = resultsTotalRepsText;
            so.FindProperty("resultsGlobalAvgMatchText").objectReferenceValue = resultsGlobalAvgMatchText;
            so.FindProperty("resultsAllFilterButton").objectReferenceValue = resultsAllFilterBtn;
            so.FindProperty("resultsAllFilterBackground").objectReferenceValue = resultsAllFilterBg;
            so.FindProperty("resultsAllFilterLabel").objectReferenceValue = resultsAllFilterLbl;
            so.FindProperty("resultsExerciseDropdown").objectReferenceValue = resultsExerciseDropdown;
            so.FindProperty("resultsListContainer").objectReferenceValue = resultsListContainer;
            so.FindProperty("resultDateHeaderTemplate").objectReferenceValue = resultDateHeaderTemplate;
            so.FindProperty("resultCardTemplate").objectReferenceValue = resultCardTemplate;
            so.FindProperty("resultsEmptyState").objectReferenceValue = resultsEmptyState;
            so.FindProperty("resultsBackButton").objectReferenceValue = resultsBackBtn;

            so.FindProperty("showCorrectionBannerToggle").objectReferenceValue = showCorrectionBannerToggle;
            so.FindProperty("audioFeedbackToggle").objectReferenceValue = audioFeedbackToggle;
            so.FindProperty("showGhostAvatarToggle").objectReferenceValue = showGhostAvatarToggle;
            so.FindProperty("showSkeletonToggle").objectReferenceValue = showSkeletonToggle;
            so.FindProperty("useFrontCameraToggle").objectReferenceValue = useFrontCameraToggle;
            so.FindProperty("ghostSpeedSlider").objectReferenceValue = ghostSpeedSlider;
            so.FindProperty("ghostSpeedValueText").objectReferenceValue = ghostSpeedValueText;
            so.FindProperty("greenThresholdSlider").objectReferenceValue = greenThresholdSlider;
            so.FindProperty("greenThresholdValueText").objectReferenceValue = greenThresholdValueText;
            so.FindProperty("reminderFreqValueText").objectReferenceValue = reminderFreqValueText;
            so.FindProperty("reminderFreqMinusButton").objectReferenceValue = reminderFreqMinusBtn;
            so.FindProperty("reminderFreqPlusButton").objectReferenceValue = reminderFreqPlusBtn;
            so.FindProperty("settingsBackButton").objectReferenceValue = settingsBackBtn;

            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void AssignMockProviderReferences(MockFeedbackProvider mockProvider, WorkoutUIManager uiManager)
        {
            SerializedObject so = new SerializedObject(mockProvider);
            so.FindProperty("uiManager").objectReferenceValue = uiManager;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetObjectArrayProperty<T>(SerializedProperty arrayProp, T[] values) where T : Object
        {
            arrayProp.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
                arrayProp.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        #endregion

        #region Procedural HD Sprite Generation (Pill, Card, Circle)

        private static ThemeSprites EnsureThemeSprites()
        {
            if (!Directory.Exists(SpritesFolder))
                Directory.CreateDirectory(SpritesFolder);

            Sprite pill = EnsureRoundedSprite($"{SpritesFolder}/PillSprite.png", 256, 128, 63f, new Vector4(64f, 0f, 64f, 0f));
            Sprite card = EnsureRoundedSprite($"{SpritesFolder}/CardSprite.png", 256, 256, 36f, new Vector4(48f, 48f, 48f, 48f), forceRegenerateIfSmaller: true);
            Sprite circle = EnsureRoundedSprite($"{SpritesFolder}/CircleSprite.png", 128, 128, 63f, Vector4.zero);
            Sprite star = EnsureStarSprite($"{SpritesFolder}/StarSprite.png", 128);

            return new ThemeSprites { pill = pill, card = card, circle = circle, star = star };
        }

        private static Sprite EnsureStarSprite(string assetPath, int size)
        {
            if (!File.Exists(assetPath))
            {
                Texture2D tex = GenerateFivePointStarTexture(size);
                File.WriteAllBytes(assetPath, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            }

            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                bool dirty = false;
                if (importer.textureType != TextureImporterType.Sprite) { importer.textureType = TextureImporterType.Sprite; dirty = true; }
                if (importer.mipmapEnabled) { importer.mipmapEnabled = false; dirty = true; }
                if (importer.textureCompression != TextureImporterCompression.Uncompressed) { importer.textureCompression = TextureImporterCompression.Uncompressed; dirty = true; }
                if (dirty) importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(assetPath)
                ?? AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
        }

        private static Texture2D GenerateFivePointStarTexture(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color32[] pixels = new Color32[size * size];

            // Build 10-vertex 5-point star polygon in normalized [-1, 1] space
            Vector2[] poly = new Vector2[10];
            float outerR = 0.88f;
            float innerR = 0.38f;
            for (int i = 0; i < 10; i++)
            {
                float angle = Mathf.PI * 0.5f + i * (Mathf.PI / 5f);
                float r = (i % 2 == 0) ? outerR : innerR;
                poly[i] = new Vector2(Mathf.Cos(angle) * r, Mathf.Sin(angle) * r);
            }

            float invHalf = 2f / size;
            for (int y = 0; y < size; y++)
            {
                float py = (y + 0.5f) * invHalf - 1f;
                for (int x = 0; x < size; x++)
                {
                    float px = (x + 0.5f) * invHalf - 1f;
                    Vector2 p = new Vector2(px, py);

                    bool inside = IsPointInPolygon(p, poly);
                    float minEdgeDist = DistanceToPolygonEdges(p, poly);
                    float signedDist = inside ? -minEdgeDist : minEdgeDist;

                    float alpha = Mathf.Clamp01(0.5f - signedDist / (invHalf * 1.4f));
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            return tex;
        }

        private static bool IsPointInPolygon(Vector2 p, Vector2[] poly)
        {
            bool inside = false;
            int j = poly.Length - 1;
            for (int i = 0; i < poly.Length; i++)
            {
                if (((poly[i].y > p.y) != (poly[j].y > p.y)) &&
                    (p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y + 1e-6f) + poly[i].x))
                {
                    inside = !inside;
                }
                j = i;
            }
            return inside;
        }

        private static float DistanceToPolygonEdges(Vector2 p, Vector2[] poly)
        {
            float minDist = float.MaxValue;
            for (int i = 0; i < poly.Length; i++)
            {
                Vector2 a = poly[i];
                Vector2 b = poly[(i + 1) % poly.Length];
                Vector2 ab = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                float d = Vector2.Distance(p, a + ab * t);
                if (d < minDist) minDist = d;
            }
            return minDist;
        }

        private static Sprite EnsureRoundedSprite(string assetPath, int width, int height, float radius, Vector4 border, bool forceRegenerateIfSmaller = false)
        {
            bool needsGenerate = !File.Exists(assetPath);
            if (!needsGenerate && forceRegenerateIfSmaller)
            {
                Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
                if (existing != null && (existing.width < width || existing.height < height))
                    needsGenerate = true;
            }

            if (needsGenerate)
            {
                Texture2D tex = GenerateRoundedRectTexture(width, height, radius);
                File.WriteAllBytes(assetPath, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
            }

            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                bool dirty = false;
                if (importer.textureType != TextureImporterType.Sprite) { importer.textureType = TextureImporterType.Sprite; dirty = true; }
                if (importer.spriteBorder != border) { importer.spriteBorder = border; dirty = true; }
                if (importer.mipmapEnabled) { importer.mipmapEnabled = false; dirty = true; }
                if (importer.textureCompression != TextureImporterCompression.Uncompressed) { importer.textureCompression = TextureImporterCompression.Uncompressed; dirty = true; }
                if (dirty) importer.SaveAndReimport();
            }

            Sprite loaded = AssetDatabase.LoadAssetAtPath<Sprite>(assetPath);
            if (loaded != null)
                return loaded;

            return AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
        }

        private static Texture2D GenerateRoundedRectTexture(int width, int height, float radius)
        {
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            Color32[] pixels = new Color32[width * height];

            float halfW = width * 0.5f;
            float halfH = height * 0.5f;
            float r = Mathf.Min(radius, Mathf.Min(halfW, halfH) - 1f);
            float innerW = halfW - r - 1f;
            float innerH = halfH - r - 1f;

            for (int y = 0; y < height; y++)
            {
                float dy = Mathf.Abs((y + 0.5f) - halfH) - innerH;
                for (int x = 0; x < width; x++)
                {
                    float dx = Mathf.Abs((x + 0.5f) - halfW) - innerW;
                    float qx = Mathf.Max(dx, 0f);
                    float qy = Mathf.Max(dy, 0f);
                    float dist = Mathf.Sqrt(qx * qx + qy * qy) + Mathf.Min(Mathf.Max(dx, dy), 0f) - r;

                    // 1.5px smooth anti-aliased edge
                    float alpha = Mathf.Clamp01(0.5f - dist / 1.5f);
                    byte a = (byte)Mathf.RoundToInt(alpha * 255f);
                    pixels[y * width + x] = new Color32(255, 255, 255, a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            return tex;
        }

        #endregion

        #region UI Factory Helpers

        private static void CheckTmpResources()
        {
            if (TMP_Settings.instance == null || TMP_Settings.defaultFontAsset == null)
            {
                Debug.LogWarning("[Rehab TrA.I.ner] TMP Essential Resources non rilevati. Importali da 'Window > TextMeshPro > Import TMP Essential Resources'.");
            }
        }

        private static void EnsureEventSystem()
        {
            if (Object.FindFirstObjectByType<EventSystem>() != null)
                return;

            GameObject esGo = new GameObject("EventSystem", typeof(EventSystem));
            Undo.RegisterCreatedObjectUndo(esGo, "Create EventSystem");

#if ENABLE_INPUT_SYSTEM
            esGo.AddComponent<InputSystemUIInputModule>();
#else
            esGo.AddComponent<StandaloneInputModule>();
#endif
        }

        private static GameObject CreateGradientBackdropPanel(string name, Transform parent)
        {
            GameObject panel = CreateFullStretchPanel(name, parent, Color.white);
            UIGradient grad = panel.AddComponent<UIGradient>();
            grad.SetColors(BgGradTop, BgGradBottom, UIGradient.Direction.Vertical);
            return panel;
        }

        private static void BuildSubScreenHeader(Transform parent, ThemeSprites sprites, string title, out Button backButton)
        {
            GameObject headerBar = CreateUIObject("HeaderBar", parent);
            RectTransform rt = headerBar.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(0f, 185f);

            Image bg = headerBar.AddComponent<Image>();
            bg.color = ColorWhiteCard;
            AddSoftShadow(headerBar);

            backButton = CreatePillButton("BackButton", headerBar.transform, "< Indietro", 30, SoftPillStart, SoftPillEnd, ColorDarkText, sprites.pill, new Vector2(215f, 82f));
            RectTransform backRt = backButton.GetComponent<RectTransform>();
            backRt.anchorMin = new Vector2(0f, 0.5f);
            backRt.anchorMax = new Vector2(0f, 0.5f);
            backRt.pivot = new Vector2(0f, 0.5f);
            backRt.anchoredPosition = new Vector2(36f, 0f);

            TMP_Text titleTxt = CreateTMPText("HeaderTitle", headerBar.transform, title, 44, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Center);
            RectTransform tRt = titleTxt.rectTransform;
            tRt.anchorMin = new Vector2(0.5f, 0.5f);
            tRt.anchorMax = new Vector2(0.5f, 0.5f);
            tRt.pivot = new Vector2(0.5f, 0.5f);
            tRt.anchoredPosition = Vector2.zero;
            tRt.sizeDelta = new Vector2(520f, 68f);
        }

        private static GameObject CreateCard(string name, Transform parent, Sprite cardSprite, Color color, Vector2 size, bool addShadow = true)
        {
            GameObject card = CreateUIObject(name, parent);
            card.GetComponent<RectTransform>().sizeDelta = size;

            // Clean crisp rectangular card (avoids 9-slice distortion across different mobile aspect ratios)
            Image img = card.AddComponent<Image>();
            img.sprite = null;
            img.type = Image.Type.Simple;
            img.color = color;

            if (addShadow)
                AddSoftShadow(card);

            return card;
        }

        /// <summary>
        /// Sets PillSprite with pixelsPerUnitMultiplier matched to target height so
        /// sliced pill ends are always perfect semicircles (never pointy on thin bars/sliders).
        /// </summary>
        private static void ConfigureRoundPillImage(Image img, Sprite pillSprite, float heightPx)
        {
            img.sprite = pillSprite;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 128f / Mathf.Max(8f, heightPx);
        }

        private static Button CreatePillButton(
            string name,
            Transform parent,
            string label,
            float fontSize,
            Color gradStart,
            Color gradEnd,
            Color textColor,
            Sprite pillSprite,
            Vector2 size)
        {
            GameObject btnGo = CreateUIObject(name, parent);
            btnGo.GetComponent<RectTransform>().sizeDelta = size;

            Image img = btnGo.AddComponent<Image>();
            ConfigureRoundPillImage(img, pillSprite, size.y);
            img.color = Color.white;

            btnGo.AddComponent<UIGradient>().SetColors(gradStart, gradEnd, UIGradient.Direction.Horizontal);
            AddSoftShadow(btnGo);

            Button button = btnGo.AddComponent<Button>();
            button.targetGraphic = img;
            ConfigureButtonTint(button);

            TMP_Text txt = CreateTMPText("Label", btnGo.transform, label, fontSize, FontStyles.Bold, textColor, TextAlignmentOptions.Center);
            StretchWithPadding(txt.rectTransform, 28f, 8f);

            return button;
        }

        private static Button CreateFlatPillButton(
            string name,
            Transform parent,
            string label,
            float fontSize,
            Color bgColor,
            Color textColor,
            Sprite pillSprite,
            Vector2 size)
        {
            GameObject btnGo = CreateUIObject(name, parent);
            btnGo.GetComponent<RectTransform>().sizeDelta = size;

            Image img = btnGo.AddComponent<Image>();
            ConfigureRoundPillImage(img, pillSprite, size.y);
            img.color = bgColor;

            Button button = btnGo.AddComponent<Button>();
            button.targetGraphic = img;
            ConfigureButtonTint(button);

            TMP_Text txt = CreateTMPText("Label", btnGo.transform, label, fontSize, FontStyles.Bold, textColor, TextAlignmentOptions.Center);
            StretchWithPadding(txt.rectTransform, 18f, 8f);

            return button;
        }

        private static Button CreateCircleIconButton(
            string name,
            Transform parent,
            string iconText,
            float fontSize,
            Color gradStart,
            Color gradEnd,
            Color textColor,
            Sprite circleSprite,
            float diameter)
        {
            GameObject btnGo = CreateUIObject(name, parent);
            btnGo.GetComponent<RectTransform>().sizeDelta = new Vector2(diameter, diameter);

            Image img = btnGo.AddComponent<Image>();
            img.sprite = circleSprite;
            img.color = Color.white;

            btnGo.AddComponent<UIGradient>().SetColors(gradStart, gradEnd, UIGradient.Direction.Diagonal);
            AddSoftShadow(btnGo);

            Button button = btnGo.AddComponent<Button>();
            button.targetGraphic = img;
            ConfigureButtonTint(button);

            TMP_Text txt = CreateTMPText("Label", btnGo.transform, iconText, fontSize, FontStyles.Bold, textColor, TextAlignmentOptions.Center);
            StretchWithPadding(txt.rectTransform, 0f, 0f);

            return button;
        }

        private static Button CreateCircleHelpButton(string name, Transform parent, Sprite circleSprite, float diameter)
        {
            GameObject btnGo = CreateUIObject(name, parent);
            btnGo.GetComponent<RectTransform>().sizeDelta = new Vector2(diameter, diameter);

            Image outerImg = btnGo.AddComponent<Image>();
            outerImg.sprite = circleSprite;
            outerImg.color = new Color(1f, 1f, 1f, 0.94f);

            GameObject innerGo = CreateUIObject("InnerCircle", btnGo.transform);
            StretchWithPadding(innerGo.GetComponent<RectTransform>(), 7f, 7f);
            Image innerImg = innerGo.AddComponent<Image>();
            innerImg.sprite = circleSprite;
            innerImg.color = new Color(0.11f, 0.25f, 0.31f, 0.90f);
            innerImg.raycastTarget = false;

            Button button = btnGo.AddComponent<Button>();
            button.targetGraphic = outerImg;
            ConfigureButtonTint(button);

            TMP_Text qMark = CreateTMPText("Label", btnGo.transform, "?", 52, FontStyles.Bold, Color.white, TextAlignmentOptions.Center);
            StretchWithPadding(qMark.rectTransform, 0f, 0f);

            return button;
        }

        private static Toggle CreateToggleRow(string name, Transform parent, string labelText, ThemeSprites sprites)
        {
            GameObject row = CreateCard(name, parent, sprites.card, new Color(0.94f, 0.98f, 0.97f, 1f), new Vector2(816f, 114f), addShadow: false);

            TMP_Text label = CreateTMPText("Label", row.transform, labelText, 32, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.MidlineLeft);
            label.textWrappingMode = TextWrappingModes.Normal;
            RectTransform lRt = label.rectTransform;
            lRt.anchorMin = new Vector2(0f, 0f);
            lRt.anchorMax = new Vector2(1f, 1f);
            lRt.offsetMin = new Vector2(36f, 10f);
            lRt.offsetMax = new Vector2(-130f, -10f);

            GameObject boxGo = CreateUIObject("CheckboxBg", row.transform);
            RectTransform boxRt = boxGo.GetComponent<RectTransform>();
            boxRt.anchorMin = new Vector2(1f, 0.5f);
            boxRt.anchorMax = new Vector2(1f, 0.5f);
            boxRt.pivot = new Vector2(1f, 0.5f);
            boxRt.anchoredPosition = new Vector2(-32f, 0f);
            boxRt.sizeDelta = new Vector2(72f, 72f);

            Image boxImg = boxGo.AddComponent<Image>();
            boxImg.sprite = sprites.circle;
            boxImg.color = ColorTrackBg;

            GameObject checkGo = CreateUIObject("Checkmark", boxGo.transform);
            StretchWithPadding(checkGo.GetComponent<RectTransform>(), 12f, 12f);
            Image checkImg = checkGo.AddComponent<Image>();
            checkImg.sprite = sprites.circle;
            checkImg.color = MintEnd;

            Toggle toggle = row.AddComponent<Toggle>();
            toggle.targetGraphic = boxImg;
            toggle.graphic = checkImg;
            toggle.isOn = true;

            return toggle;
        }

        private static TMP_InputField CreateRoundedInputField(string name, Transform parent, string placeholderText, ThemeSprites sprites, Vector2 size)
        {
            GameObject go = CreateUIObject(name, parent);
            go.GetComponent<RectTransform>().sizeDelta = size;

            Image bg = go.AddComponent<Image>();
            ConfigureRoundPillImage(bg, sprites.pill, size.y);
            bg.color = new Color(0.93f, 0.97f, 0.96f, 1f);

            GameObject textArea = CreateUIObject("TextArea", go.transform);
            StretchWithPadding(textArea.GetComponent<RectTransform>(), 38f, 12f);
            textArea.AddComponent<RectMask2D>();

            TMP_Text placeholder = CreateTMPText("Placeholder", textArea.transform, placeholderText, 30, FontStyles.Italic, ColorMutedText, TextAlignmentOptions.MidlineLeft);
            StretchWithPadding(placeholder.rectTransform, 0f, 0f);

            TMP_Text textComp = CreateTMPText("Text", textArea.transform, string.Empty, 32, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.MidlineLeft);
            StretchWithPadding(textComp.rectTransform, 0f, 0f);

            TMP_InputField input = go.AddComponent<TMP_InputField>();
            input.targetGraphic = bg;
            input.textViewport = textArea.GetComponent<RectTransform>();
            input.textComponent = textComp;
            input.placeholder = placeholder;
            input.characterLimit = 28;
            input.caretColor = ColorTealAccent;
            input.customCaretColor = true;

            return input;
        }

        private static TMP_Dropdown CreateRoundedDropdown(string name, Transform parent, string[] options, ThemeSprites sprites, Vector2 size)
        {
            GameObject go = CreateUIObject(name, parent);
            go.GetComponent<RectTransform>().sizeDelta = size;

            Image bg = go.AddComponent<Image>();
            ConfigureRoundPillImage(bg, sprites.pill, size.y);
            bg.color = ColorWhiteCard;
            AddSoftShadow(go);

            TMP_Text captionTxt = CreateTMPText("Label", go.transform, options.Length > 0 ? options[0] : string.Empty, 28, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.MidlineLeft);
            RectTransform cRt = captionTxt.rectTransform;
            cRt.anchorMin = Vector2.zero; cRt.anchorMax = Vector2.one;
            cRt.offsetMin = new Vector2(36f, 6f); cRt.offsetMax = new Vector2(-84f, -6f);

            TMP_Text arrowTxt = CreateTMPText("Arrow", go.transform, "v", 28, FontStyles.Bold, ColorTealAccent, TextAlignmentOptions.Center);
            RectTransform aRt = arrowTxt.rectTransform;
            aRt.anchorMin = new Vector2(1f, 0.5f); aRt.anchorMax = new Vector2(1f, 0.5f); aRt.pivot = new Vector2(1f, 0.5f);
            aRt.anchoredPosition = new Vector2(-26f, 0f);
            aRt.sizeDelta = new Vector2(46f, 46f);

            // Dropdown Template ScrollView
            GameObject templateGo = CreateCard("Template", go.transform, sprites.card, ColorWhiteCard, new Vector2(0f, 460f));
            RectTransform tRt = templateGo.GetComponent<RectTransform>();
            tRt.anchorMin = new Vector2(0f, 0f); tRt.anchorMax = new Vector2(1f, 0f); tRt.pivot = new Vector2(0.5f, 1f);
            tRt.anchoredPosition = new Vector2(0f, -8f);
            tRt.sizeDelta = new Vector2(0f, 460f);

            ScrollRect sr = templateGo.AddComponent<ScrollRect>();
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;

            GameObject viewport = CreateUIObject("Viewport", templateGo.transform);
            StretchWithPadding(viewport.GetComponent<RectTransform>(), 8f, 8f);
            viewport.AddComponent<RectMask2D>();
            sr.viewport = viewport.GetComponent<RectTransform>();

            GameObject content = CreateUIObject("Content", viewport.transform);
            RectTransform ctRt = content.GetComponent<RectTransform>();
            ctRt.anchorMin = new Vector2(0f, 1f); ctRt.anchorMax = new Vector2(1f, 1f); ctRt.pivot = new Vector2(0.5f, 1f);
            ctRt.anchoredPosition = Vector2.zero;
            ctRt.sizeDelta = new Vector2(0f, 76f);
            sr.content = ctRt;

            // Item Template
            GameObject itemGo = CreateUIObject("Item", content.transform);
            RectTransform iRt = itemGo.GetComponent<RectTransform>();
            iRt.anchorMin = new Vector2(0f, 0.5f); iRt.anchorMax = new Vector2(1f, 0.5f); iRt.pivot = new Vector2(0.5f, 0.5f);
            iRt.sizeDelta = new Vector2(0f, 72f);

            Image itemBg = itemGo.AddComponent<Image>();
            itemBg.color = new Color(0.95f, 0.99f, 0.98f, 1f);

            GameObject itemCheck = CreateUIObject("ItemCheckmark", itemGo.transform);
            RectTransform icRt = itemCheck.GetComponent<RectTransform>();
            icRt.anchorMin = new Vector2(0f, 0.5f); icRt.anchorMax = new Vector2(0f, 0.5f); icRt.pivot = new Vector2(0f, 0.5f);
            icRt.anchoredPosition = new Vector2(22f, 0f);
            icRt.sizeDelta = new Vector2(22f, 22f);
            Image icImg = itemCheck.AddComponent<Image>();
            icImg.sprite = sprites.circle;
            icImg.color = ColorTealAccent;

            TMP_Text itemLabel = CreateTMPText("ItemLabel", itemGo.transform, "Option", 28, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.MidlineLeft);
            RectTransform ilRt = itemLabel.rectTransform;
            ilRt.anchorMin = Vector2.zero; ilRt.anchorMax = Vector2.one;
            ilRt.offsetMin = new Vector2(58f, 4f); ilRt.offsetMax = new Vector2(-20f, -4f);

            Toggle itemToggle = itemGo.AddComponent<Toggle>();
            itemToggle.targetGraphic = itemBg;
            itemToggle.graphic = icImg;

            templateGo.SetActive(false);

            TMP_Dropdown dropdown = go.AddComponent<TMP_Dropdown>();
            dropdown.targetGraphic = bg;
            dropdown.template = tRt;
            dropdown.captionText = captionTxt;
            dropdown.itemText = itemLabel;
            dropdown.options.Clear();
            for (int i = 0; i < options.Length; i++)
                dropdown.options.Add(new TMP_Dropdown.OptionData(options[i]));
            dropdown.value = 0;
            dropdown.RefreshShownValue();

            return dropdown;
        }

        private static Slider CreateSlider(string name, Transform parent, ThemeSprites sprites, float min, float max, float defaultVal)
        {
            GameObject sliderGo = CreateUIObject(name, parent);
            Slider slider = sliderGo.AddComponent<Slider>();
            slider.minValue = min;
            slider.maxValue = max;
            slider.wholeNumbers = true;
            slider.value = defaultVal;

            GameObject bgGo = CreateUIObject("Background", sliderGo.transform);
            RectTransform bgRt = bgGo.GetComponent<RectTransform>();
            bgRt.anchorMin = new Vector2(0f, 0.30f);
            bgRt.anchorMax = new Vector2(1f, 0.70f);
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            Image bgImg = bgGo.AddComponent<Image>();
            ConfigureRoundPillImage(bgImg, sprites.pill, 24f);
            bgImg.color = ColorTrackBg;

            GameObject fillArea = CreateUIObject("FillArea", sliderGo.transform);
            RectTransform faRt = fillArea.GetComponent<RectTransform>();
            faRt.anchorMin = new Vector2(0f, 0.30f);
            faRt.anchorMax = new Vector2(1f, 0.70f);
            faRt.offsetMin = Vector2.zero;
            faRt.offsetMax = Vector2.zero;

            GameObject fillGo = CreateUIObject("Fill", fillArea.transform);
            StretchWithPadding(fillGo.GetComponent<RectTransform>(), 0f, 0f);
            Image fillImg = fillGo.AddComponent<Image>();
            ConfigureRoundPillImage(fillImg, sprites.pill, 24f);
            fillImg.color = MintEnd;

            GameObject handleArea = CreateUIObject("HandleSlideArea", sliderGo.transform);
            StretchWithPadding(handleArea.GetComponent<RectTransform>(), 28f, 0f);

            GameObject handleGo = CreateUIObject("Handle", handleArea.transform);
            RectTransform hRt = handleGo.GetComponent<RectTransform>();
            hRt.anchorMin = new Vector2(0.5f, 0.5f);
            hRt.anchorMax = new Vector2(0.5f, 0.5f);
            hRt.pivot = new Vector2(0.5f, 0.5f);
            hRt.sizeDelta = new Vector2(54f, 54f);
            Image handleImg = handleGo.AddComponent<Image>();
            handleImg.sprite = sprites.circle;
            handleImg.color = ColorWhiteCard;
            AddSoftShadow(handleGo);

            slider.fillRect = fillGo.GetComponent<RectTransform>();
            slider.handleRect = handleGo.GetComponent<RectTransform>();
            slider.targetGraphic = handleImg;

            return slider;
        }

        private static void ConfigureButtonTint(Button button)
        {
            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.95f, 0.98f, 1.00f, 1f);
            colors.pressedColor = new Color(0.84f, 0.90f, 0.92f, 1f);
            colors.selectedColor = Color.white;
            button.colors = colors;
        }

        private static void AddSoftShadow(GameObject go)
        {
            Shadow shadow = go.AddComponent<Shadow>();
            shadow.effectColor = ColorDropShadow;
            shadow.effectDistance = new Vector2(0f, -8f);
        }

        private static GameObject CreateUIObject(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        private static GameObject CreateFullStretchPanel(string name, Transform parent, Color backgroundColor)
        {
            GameObject panel = CreateUIObject(name, parent);
            StretchWithPadding(panel.GetComponent<RectTransform>(), 0f, 0f);

            if (backgroundColor.a > 0f)
            {
                Image img = panel.AddComponent<Image>();
                img.color = backgroundColor;
            }

            return panel;
        }

        private static TMP_Text CreateTMPText(
            string name,
            Transform parent,
            string text,
            float fontSize,
            FontStyles style,
            Color color,
            TextAlignmentOptions alignment)
        {
            GameObject go = CreateUIObject(name, parent);
            TextMeshProUGUI tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = alignment;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static TMP_Text CreateStatRow(string name, Transform parent, string placeholder)
        {
            TMP_Text txt = CreateTMPText(name, parent, placeholder, 36, FontStyles.Bold, ColorDarkText, TextAlignmentOptions.Left);
            txt.rectTransform.sizeDelta = new Vector2(780f, 68f);
            return txt;
        }

        private static void SetTopCenterRect(RectTransform rt, float yOffset, float width, float height)
        {
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, yOffset);
            rt.sizeDelta = new Vector2(width, height);
        }

        private static void StretchWithPadding(RectTransform rt, float horizontalPadding, float verticalPadding)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(horizontalPadding, verticalPadding);
            rt.offsetMax = new Vector2(-horizontalPadding, -verticalPadding);
        }

        #endregion
    }
}
