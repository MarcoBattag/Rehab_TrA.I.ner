using System.Collections;
using RehabTrainer.AI;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace RehabTrainer.AR_UI
{
    /// <summary>
    /// Ultra-lightweight startup Welcome/Loading screen (Scene_Welcome, build index 0).
    /// Renders immediately on app launch in the "AR Breeze" theme, keeps itself alive across
    /// the async load of SceneAR_UI, waits for PosePipelineController initialization to finish,
    /// and fades out smoothly so the user never sees the main scene freezing/loading.
    /// </summary>
    public class WelcomeScreenController : MonoBehaviour
    {
        [Header("Target Scene")]
        [SerializeField] private string mainSceneName = "SceneAR_UI";
        [SerializeField, Min(0.2f)] private float minimumDisplaySeconds = 0.8f;
        [SerializeField, Min(0.1f)] private float fadeOutDuration = 0.35f;
        [SerializeField, Min(1f)] private float maxAiInitWaitSeconds = 3.5f;

        // "AR Breeze" palette (matches BuildTestUI)
        private static readonly Color BgGradTop       = new Color(0.90f, 0.98f, 0.95f, 1.00f);
        private static readonly Color BgGradBottom    = new Color(0.80f, 0.93f, 0.98f, 1.00f);
        private static readonly Color MintStart       = new Color(0.49f, 0.91f, 0.62f, 1.00f);
        private static readonly Color MintEnd         = new Color(0.12f, 0.77f, 0.64f, 1.00f);
        private static readonly Color ColorDarkText   = new Color(0.12f, 0.27f, 0.33f, 1.00f);
        private static readonly Color ColorMutedText  = new Color(0.36f, 0.50f, 0.56f, 1.00f);
        private static readonly Color ColorTrackBg    = new Color(0.83f, 0.91f, 0.94f, 1.00f);

        private CanvasGroup _canvasGroup;
        private RectTransform _progressFillRt;
        private TMP_Text _statusText;
        private RectTransform _badgeRt;
        private Sprite _circleSprite;
        private Sprite _pillSprite;
        private Texture2D _circleTex;
        private Texture2D _pillTex;

        private float _displayedProgress;
        private float _targetProgress;

        private void Awake()
        {
            Application.targetFrameRate = 60;
            Screen.fullScreen = false;
            Screen.orientation = ScreenOrientation.Portrait;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;

            DontDestroyOnLoad(gameObject);
            BuildLightweightUI();
        }

        private void Start()
        {
            StartCoroutine(LoadMainSceneRoutine());
        }

        private void Update()
        {
            if (_progressFillRt != null)
            {
                _displayedProgress = Mathf.MoveTowards(_displayedProgress, _targetProgress, Time.unscaledDeltaTime * 1.4f);
                _progressFillRt.anchorMax = new Vector2(Mathf.Clamp01(_displayedProgress), 1f);
            }

            if (_badgeRt != null)
            {
                float pulse = 1f + Mathf.Sin(Time.unscaledTime * 2.8f) * 0.035f;
                _badgeRt.localScale = new Vector3(pulse, pulse, 1f);
            }
        }

        private void OnDestroy()
        {
            if (_circleSprite != null) Destroy(_circleSprite);
            if (_pillSprite != null) Destroy(_pillSprite);
            if (_circleTex != null) Destroy(_circleTex);
            if (_pillTex != null) Destroy(_pillTex);
        }

        private IEnumerator LoadMainSceneRoutine()
        {
            float startTime = Time.unscaledTime;
            _targetProgress = 0.12f;
            SetStatus("Avvio in corso...");

            // Yield two frames so the lightweight Welcome UI is guaranteed to render immediately
            yield return null;
            yield return null;

            AsyncOperation loadOp = SceneManager.LoadSceneAsync(mainSceneName, LoadSceneMode.Single);
            if (loadOp == null)
            {
                Debug.LogError($"[WelcomeScreenController] Impossibile trovare la scena '{mainSceneName}' nelle Build Settings.");
                yield break;
            }

            loadOp.allowSceneActivation = false;
            SetStatus("Caricamento dell'ambiente AR...");

            while (loadOp.progress < 0.9f)
            {
                float normalized = Mathf.Clamp01(loadOp.progress / 0.9f);
                _targetProgress = Mathf.Lerp(0.15f, 0.72f, normalized);
                yield return null;
            }

            _targetProgress = 0.78f;
            SetStatus("Preparazione dell'interfaccia...");
            loadOp.allowSceneActivation = true;

            while (!loadOp.isDone)
            {
                yield return null;
            }

            // Wait one frame for Awake/Start in SceneAR_UI
            yield return null;

            // Wait for AI PosePipelineController to finish compiling ONNX models (bounded by timeout)
            PosePipelineController aiPipeline = FindFirstObjectByType<PosePipelineController>(FindObjectsInactive.Include);
            if (aiPipeline != null && aiPipeline.gameObject.activeInHierarchy && aiPipeline.enabled)
            {
                SetStatus("Inizializzazione del tracciamento AI...");
                float aiWaitStart = Time.unscaledTime;
                while (!aiPipeline.IsEstimatorInitialized && (Time.unscaledTime - aiWaitStart) < maxAiInitWaitSeconds)
                {
                    float frac = Mathf.Clamp01((Time.unscaledTime - aiWaitStart) / maxAiInitWaitSeconds);
                    _targetProgress = Mathf.Lerp(0.80f, 0.95f, frac);
                    yield return null;
                }
            }

            _targetProgress = 1f;
            SetStatus("Pronto!");

            // Ensure minimum display duration so the transition feels intentional and never flickers
            while ((Time.unscaledTime - startTime) < minimumDisplaySeconds || _displayedProgress < 0.98f)
            {
                yield return null;
            }

            // Smooth fade-out revealing the already-initialized main UI
            if (_canvasGroup != null)
            {
                _canvasGroup.blocksRaycasts = false;
                float elapsed = 0f;
                while (elapsed < fadeOutDuration)
                {
                    elapsed += Time.unscaledDeltaTime;
                    _canvasGroup.alpha = 1f - Mathf.Clamp01(elapsed / fadeOutDuration);
                    yield return null;
                }
                _canvasGroup.alpha = 0f;
            }

            Destroy(gameObject);
        }

        private void SetStatus(string message)
        {
            if (_statusText != null)
                _statusText.text = message;
        }

        private void BuildLightweightUI()
        {
            _circleSprite = CreateCircleSprite(128, out _circleTex);
            _pillSprite = CreatePillSprite(128, 48, out _pillTex);

            GameObject canvasGo = new GameObject("WelcomeCanvas",
                typeof(RectTransform),
                typeof(Canvas),
                typeof(CanvasScaler),
                typeof(CanvasGroup));
            canvasGo.transform.SetParent(transform, false);

            Canvas canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000;

            CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080f, 1920f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            _canvasGroup = canvasGo.GetComponent<CanvasGroup>();
            _canvasGroup.alpha = 1f;
            _canvasGroup.blocksRaycasts = true;
            _canvasGroup.interactable = false;

            // Full-bleed gradient background
            GameObject bgGo = CreateUIObject("Backdrop", canvasGo.transform);
            StretchFull(bgGo.GetComponent<RectTransform>());
            Image bgImg = bgGo.AddComponent<Image>();
            bgImg.color = Color.white;
            bgGo.AddComponent<UIGradient>().SetColors(BgGradTop, BgGradBottom, UIGradient.Direction.Vertical);

            // Safe area content container
            GameObject safeGo = CreateUIObject("SafeContent", bgGo.transform);
            StretchFull(safeGo.GetComponent<RectTransform>());
            safeGo.AddComponent<SafeAreaFitter>();

            // Center cluster
            GameObject centerGo = CreateUIObject("CenterCluster", safeGo.transform);
            RectTransform centerRt = centerGo.GetComponent<RectTransform>();
            centerRt.anchorMin = new Vector2(0.5f, 0.5f);
            centerRt.anchorMax = new Vector2(0.5f, 0.5f);
            centerRt.pivot = new Vector2(0.5f, 0.5f);
            centerRt.anchoredPosition = new Vector2(0f, 60f);
            centerRt.sizeDelta = new Vector2(900f, 620f);

            // Circular Mint Emblem
            GameObject badgeGo = CreateUIObject("BrandBadge", centerGo.transform);
            _badgeRt = badgeGo.GetComponent<RectTransform>();
            _badgeRt.anchorMin = new Vector2(0.5f, 1f);
            _badgeRt.anchorMax = new Vector2(0.5f, 1f);
            _badgeRt.pivot = new Vector2(0.5f, 1f);
            _badgeRt.anchoredPosition = new Vector2(0f, -20f);
            _badgeRt.sizeDelta = new Vector2(180f, 180f);

            Image badgeImg = badgeGo.AddComponent<Image>();
            badgeImg.sprite = _circleSprite;
            badgeImg.color = Color.white;
            badgeGo.AddComponent<UIGradient>().SetColors(MintStart, MintEnd, UIGradient.Direction.Diagonal);

            TMP_Text badgeTxt = CreateTMP("BadgeIcon", badgeGo.transform, "AR", 66, FontStyles.Bold, Color.white);
            StretchFull(badgeTxt.rectTransform);

            // App Title
            TMP_Text titleTxt = CreateTMP("Title", centerGo.transform, "Rehab TrA.I.ner", 72, FontStyles.Bold, ColorDarkText);
            RectTransform titleRt = titleTxt.rectTransform;
            titleRt.anchorMin = new Vector2(0.5f, 1f);
            titleRt.anchorMax = new Vector2(0.5f, 1f);
            titleRt.pivot = new Vector2(0.5f, 1f);
            titleRt.anchoredPosition = new Vector2(0f, -238f);
            titleRt.sizeDelta = new Vector2(880f, 92f);

            // Subtitle
            TMP_Text subTxt = CreateTMP("Subtitle", centerGo.transform, "Il tuo personal trainer AR per la riabilitazione", 30, FontStyles.Normal, ColorMutedText);
            RectTransform subRt = subTxt.rectTransform;
            subRt.anchorMin = new Vector2(0.5f, 1f);
            subRt.anchorMax = new Vector2(0.5f, 1f);
            subRt.pivot = new Vector2(0.5f, 1f);
            subRt.anchoredPosition = new Vector2(0f, -340f);
            subRt.sizeDelta = new Vector2(860f, 56f);

            // Progress Bar Track
            GameObject trackGo = CreateUIObject("ProgressTrack", centerGo.transform);
            RectTransform trackRt = trackGo.GetComponent<RectTransform>();
            trackRt.anchorMin = new Vector2(0.5f, 0f);
            trackRt.anchorMax = new Vector2(0.5f, 0f);
            trackRt.pivot = new Vector2(0.5f, 0f);
            trackRt.anchoredPosition = new Vector2(0f, 92f);
            trackRt.sizeDelta = new Vector2(640f, 22f);

            Image trackImg = trackGo.AddComponent<Image>();
            trackImg.sprite = _pillSprite;
            trackImg.type = Image.Type.Sliced;
            trackImg.color = ColorTrackBg;
            trackGo.AddComponent<RectMask2D>();

            // Progress Bar Fill
            GameObject fillGo = CreateUIObject("ProgressFill", trackGo.transform);
            _progressFillRt = fillGo.GetComponent<RectTransform>();
            _progressFillRt.anchorMin = new Vector2(0f, 0f);
            _progressFillRt.anchorMax = new Vector2(0.08f, 1f);
            _progressFillRt.offsetMin = Vector2.zero;
            _progressFillRt.offsetMax = Vector2.zero;

            Image fillImg = fillGo.AddComponent<Image>();
            fillImg.sprite = _pillSprite;
            fillImg.type = Image.Type.Sliced;
            fillImg.color = Color.white;
            fillGo.AddComponent<UIGradient>().SetColors(MintStart, MintEnd, UIGradient.Direction.Horizontal);

            // Status Text
            _statusText = CreateTMP("StatusText", centerGo.transform, "Avvio in corso...", 26, FontStyles.Normal, ColorMutedText);
            RectTransform statusRt = _statusText.rectTransform;
            statusRt.anchorMin = new Vector2(0.5f, 0f);
            statusRt.anchorMax = new Vector2(0.5f, 0f);
            statusRt.pivot = new Vector2(0.5f, 0f);
            statusRt.anchoredPosition = new Vector2(0f, 28f);
            statusRt.sizeDelta = new Vector2(760f, 44f);
        }

        private static GameObject CreateUIObject(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static TMP_Text CreateTMP(string name, Transform parent, string content, float fontSize, FontStyles style, Color color)
        {
            GameObject go = CreateUIObject(name, parent);
            TextMeshProUGUI tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = content;
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static Sprite CreateCircleSprite(int size, out Texture2D tex)
        {
            tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            float half = (size - 1) * 0.5f;
            float radius = half - 1.5f;
            Color32[] pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float dy = y - half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Clamp01(radius - dist + 1f);
                    byte a = (byte)Mathf.RoundToInt(alpha * 255f);
                    pixels[y * size + x] = new Color32(255, 255, 255, a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite CreatePillSprite(int width, int height, out Texture2D tex)
        {
            tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            float radius = (height - 2) * 0.5f;
            float leftCenter = radius + 1f;
            float rightCenter = width - radius - 2f;
            float midY = (height - 1) * 0.5f;
            Color32[] pixels = new Color32[width * height];

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float clampedX = Mathf.Clamp(x, leftCenter, rightCenter);
                    float dx = x - clampedX;
                    float dy = y - midY;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float alpha = Mathf.Clamp01(radius - dist + 1f);
                    byte a = (byte)Mathf.RoundToInt(alpha * 255f);
                    pixels[y * width + x] = new Color32(255, 255, 255, a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            float border = height * 0.5f;
            return Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(border, 0f, border, 0f));
        }
    }
}
