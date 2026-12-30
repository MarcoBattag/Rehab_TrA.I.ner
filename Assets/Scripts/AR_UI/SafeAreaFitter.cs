using UnityEngine;

namespace RehabTrainer.AR_UI
{
    /// <summary>
    /// Dynamically adapts a UI RectTransform to Unity's Screen.safeArea so headers, titles,
    /// and interactive controls never overlap front camera cutouts (punch-holes / notches),
    /// rounded corners, or bottom system navigation bars across any Android/iOS device
    /// in both Portrait and Landscape orientations.
    ///
    /// Use <see cref="WrapPanelChildren"/> on full-screen gradient panels so the panel's
    /// backdrop stays edge-to-edge while all child content stays cleanly inside the safe area.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public class SafeAreaFitter : MonoBehaviour
    {
        [SerializeField] private bool conformTop = true;
        [SerializeField] private bool conformBottom = true;
        [SerializeField] private bool conformLeft = true;
        [SerializeField] private bool conformRight = true;

        private RectTransform _rectTransform;
        private Rect _lastSafeArea = new Rect(0, 0, 0, 0);
        private Vector2Int _lastScreenSize = new Vector2Int(0, 0);
        private ScreenOrientation _lastOrientation = ScreenOrientation.AutoRotation;

        private void Awake()
        {
            _rectTransform = GetComponent<RectTransform>();
            ApplySafeArea(force: true);
        }

        private void OnEnable()
        {
            if (_rectTransform == null)
                _rectTransform = GetComponent<RectTransform>();
            ApplySafeArea(force: true);
        }

        private void Update()
        {
            if (Screen.safeArea != _lastSafeArea ||
                Screen.width != _lastScreenSize.x ||
                Screen.height != _lastScreenSize.y ||
                Screen.orientation != _lastOrientation)
            {
                ApplySafeArea(force: false);
            }
        }

        /// <summary>
        /// Keeps the OS status bar and navigation bar visible like modern mobile apps
        /// instead of immersive fullscreen mode.
        /// </summary>
        public static void ApplyModernSystemBars()
        {
            Screen.fullScreen = false;
        }

        /// <summary>
        /// Wraps all direct children of a full-screen panel into an inner SafeAreaContainer
        /// fitted to Screen.safeArea, keeping the panel's own backdrop Image/UIGradient full-bleed.
        /// Idempotent: calling it multiple times on the same panel is safe.
        /// </summary>
        public static RectTransform WrapPanelChildren(GameObject panel)
        {
            if (panel == null)
                return null;

            Transform panelTr = panel.transform;
            Transform existing = panelTr.Find("SafeAreaContainer");
            if (existing != null)
            {
                if (existing.GetComponent<SafeAreaFitter>() == null)
                    existing.gameObject.AddComponent<SafeAreaFitter>();
                return existing as RectTransform;
            }

            int childCount = panelTr.childCount;
            Transform[] children = new Transform[childCount];
            for (int i = 0; i < childCount; i++)
            {
                children[i] = panelTr.GetChild(i);
            }

            GameObject containerGo = new GameObject("SafeAreaContainer", typeof(RectTransform));
            containerGo.transform.SetParent(panelTr, false);
            containerGo.transform.SetAsFirstSibling();

            RectTransform containerRt = containerGo.GetComponent<RectTransform>();
            containerRt.anchorMin = Vector2.zero;
            containerRt.anchorMax = Vector2.one;
            containerRt.offsetMin = Vector2.zero;
            containerRt.offsetMax = Vector2.zero;

            for (int i = 0; i < children.Length; i++)
            {
                if (children[i] != null)
                    children[i].SetParent(containerGo.transform, false);
            }

            SafeAreaFitter fitter = containerGo.AddComponent<SafeAreaFitter>();
            fitter.ApplySafeArea(force: true);
            return containerRt;
        }

        public void ApplySafeArea(bool force)
        {
            if (_rectTransform == null)
                return;

            int screenW = Screen.width;
            int screenH = Screen.height;
            if (screenW <= 0 || screenH <= 0)
                return;

            Rect safe = Screen.safeArea;
            if (!force &&
                safe == _lastSafeArea &&
                screenW == _lastScreenSize.x &&
                screenH == _lastScreenSize.y &&
                Screen.orientation == _lastOrientation)
            {
                return;
            }

            _lastSafeArea = safe;
            _lastScreenSize = new Vector2Int(screenW, screenH);
            _lastOrientation = Screen.orientation;

            Vector2 anchorMin = safe.position;
            Vector2 anchorMax = safe.position + safe.size;

            anchorMin.x = conformLeft ? Mathf.Clamp01(anchorMin.x / screenW) : 0f;
            anchorMin.y = conformBottom ? Mathf.Clamp01(anchorMin.y / screenH) : 0f;
            anchorMax.x = conformRight ? Mathf.Clamp01(anchorMax.x / screenW) : 1f;
            anchorMax.y = conformTop ? Mathf.Clamp01(anchorMax.y / screenH) : 1f;

            // Guard against degenerate rects on transient orientation switches
            if (anchorMax.x <= anchorMin.x + 0.1f || anchorMax.y <= anchorMin.y + 0.1f)
            {
                anchorMin = Vector2.zero;
                anchorMax = Vector2.one;
            }

            _rectTransform.anchorMin = anchorMin;
            _rectTransform.anchorMax = anchorMax;
            _rectTransform.offsetMin = Vector2.zero;
            _rectTransform.offsetMax = Vector2.zero;
        }
    }

    /// <summary>
    /// Automatically scales down a fixed-height centered card when the parent SafeAreaContainer
    /// (minus any top header bar) is shorter than the card, preventing top-header overlap or bottom clipping
    /// on shorter Android screens / devices with tall system bars.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public class SafeAreaCardFitter : MonoBehaviour
    {
        private RectTransform _cardRt;
        private RectTransform _containerRt;
        private float _headerReservedHeight;
        private Vector2 _baseAnchoredPos;
        private bool _initialized;
        private Vector2 _lastContainerSize;

        public void Configure(RectTransform container, float headerReservedHeight)
        {
            _cardRt = GetComponent<RectTransform>();
            _containerRt = container;
            _headerReservedHeight = Mathf.Max(0f, headerReservedHeight);
            if (!_initialized && _cardRt != null)
            {
                _baseAnchoredPos = _cardRt.anchoredPosition;
                _initialized = true;
            }
            UpdateFit(force: true);
        }

        private void OnEnable()
        {
            UpdateFit(force: true);
        }

        private void LateUpdate()
        {
            UpdateFit(force: false);
        }

        private void UpdateFit(bool force)
        {
            if (!_initialized || _cardRt == null || _containerRt == null)
                return;

            Vector2 size = _containerRt.rect.size;
            if (size.x < 10f || size.y < 10f)
                return;

            if (!force && (size - _lastContainerSize).sqrMagnitude < 0.25f)
                return;

            _lastContainerSize = size;

            float bottomMargin = 32f;
            float availH = Mathf.Max(200f, size.y - _headerReservedHeight - bottomMargin);
            float availW = Mathf.Max(200f, size.x - 40f);

            float cardH = Mathf.Max(1f, _cardRt.rect.height);
            float cardW = Mathf.Max(1f, _cardRt.rect.width);

            float scale = Mathf.Min(1f, availH / cardH, availW / cardW);
            _cardRt.localScale = new Vector3(scale, scale, 1f);

            // Center vertically inside the free region below the header bar
            float freeCenterOffsetY = -(_headerReservedHeight - bottomMargin) * 0.5f;
            _cardRt.anchoredPosition = _headerReservedHeight > 60f
                ? new Vector2(_baseAnchoredPos.x, freeCenterOffsetY)
                : _baseAnchoredPos;
        }
    }
}
