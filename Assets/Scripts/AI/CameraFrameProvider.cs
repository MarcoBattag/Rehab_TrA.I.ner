using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Video;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

namespace RehabTrainer.AI
{
    /// <summary>
    /// Module 1 — Unified Camera Input &amp; Pre-processing.
    /// Captures frames from:
    ///   - WebCamTexture (PC / Unity Editor testing)
    ///   - ARCameraManager (Android AR Foundation / ARCore)
    ///   - Optional VideoClip or static Texture (for testing without a physical webcam)
    /// Normalizes rotation/mirroring and outputs an aspect-preserving letterboxed square RenderTexture.
    /// </summary>
    public class CameraFrameProvider : MonoBehaviour
    {
        public enum InputSourceMode
        {
            Auto,
            WebCam,
            ARCamera,
            TestVideoOrTexture
        }

        [Header("Camera Source")]
        [Tooltip("Auto uses ARCameraManager on Android when assigned & active, otherwise WebCamTexture (or fallback test media if no webcam exists).")]
        [SerializeField] private InputSourceMode sourceMode = InputSourceMode.Auto;
        [SerializeField] private ARCameraManager arCameraManager;
        [SerializeField] private int preferredWebCamIndex = 0;
        [SerializeField] private bool preferFrontCamera = true;
        [SerializeField] private int requestedWidth = 1280;
        [SerializeField] private int requestedHeight = 720;
        [SerializeField] private int requestedFps = 30;

        [Header("Optional Test Media (PC without WebCam)")]
        [Tooltip("Optional video clip of a person performing exercises for repeatable testing in Editor.")]
        [SerializeField] private VideoClip testVideoClip;
        [Tooltip("Optional static image of a person for quick sanity testing.")]
        [SerializeField] private Texture testStaticTexture;

        [Header("Output RenderTexture")]
        [Tooltip("Resolution of the oriented & letterboxed square frame (>= 256 recommended).")]
        [SerializeField, Range(256, 1024)] private int squareFrameSize = 512;
        [Tooltip("Mirror horizontally (selfie view for PC webcam / front mobile camera).")]
        [SerializeField] private bool mirrorHorizontally = true;

        [Header("GPU Preprocessing Shader")]
        [SerializeField] private Shader preprocessShader;

        private static readonly int LetterboxScaleOffsetId = Shader.PropertyToID("_LetterboxScaleOffset");
        private static readonly int OrientParamsId = Shader.PropertyToID("_OrientParams");

        private WebCamTexture _webCamTexture;
        private RenderTexture _rawWebCamCopyRT;
        private Texture2D _arCpuTexture;
        private VideoPlayer _videoPlayer;
        private RenderTexture _videoRT;
        private RenderTexture _squareFrameRT;
        private Material _preprocessMaterial;

        private enum ActiveSourceKind
        {
            None,
            WebCam,
            ARCamera,
            Video,
            StaticTexture
        }

        private ActiveSourceKind _activeSource = ActiveSourceKind.None;
        private bool _hasNewFrame;
        private bool _waitingForCameraPermission;
        private bool _cameraPermissionRequested;
        private bool _usingDefaultWebCamResolution;
        private bool _useExplicitDeviceIndex;
        private int _activeWebCamDeviceIndex;
        private int _androidFallbackAttempts;
        private float _webCamStartTimestamp;
        private float _lastWebCamProcessTime;
        private long _lastVideoFrame = -1;
        private int _sourceWidth;
        private int _sourceHeight;
        private Vector4 _letterboxScaleOffset = new Vector4(1f, 1f, 0f, 0f);

        /// <summary>When true (e.g. inside menus or '?' guide), pauses GPU frame blitting without closing the camera hardware.</summary>
        public bool IsProcessingPaused { get; set; }

        /// <summary>Oriented &amp; letterboxed square RenderTexture ready for BlazePose inference and UI preview.</summary>
        public RenderTexture SquareFrameTexture => _squareFrameRT;

        /// <summary>True when a source is active and has produced valid frame dimensions.</summary>
        public bool IsReady => _activeSource != ActiveSourceKind.None && _squareFrameRT != null && _sourceWidth > 16 && _sourceHeight > 16;

        /// <summary>True when actively reading frames from ARCameraManager.</summary>
        public bool IsUsingARCamera => _activeSource == ActiveSourceKind.ARCamera;

        /// <summary>Human-readable description of the active input source.</summary>
        public string ActiveCameraName { get; private set; } = "Initializing...";

        /// <summary>Horizontal mirror toggle (selfie mode).</summary>
        public bool MirrorHorizontally
        {
            get => mirrorHorizontally;
            set => mirrorHorizontally = value;
        }

        /// <summary>Letterbox content scale &amp; offset (scaleX, scaleY, offsetX, offsetY) inside SquareFrameTexture.</summary>
        public Vector4 LetterboxScaleOffset => _letterboxScaleOffset;

        /// <summary>Oriented source aspect ratio (width / height) before square letterboxing.</summary>
        public float OrientedAspectRatio => _sourceHeight > 0 ? (float)_sourceWidth / _sourceHeight : 1f;

        /// <summary>Raised each time SquareFrameTexture is updated with a fresh frame.</summary>
        public event Action<RenderTexture> OnFrameUpdated;

        private void Awake()
        {
            _useExplicitDeviceIndex = preferredWebCamIndex > 0 && !preferFrontCamera;
            EnsureResources();
        }

        private void OnEnable()
        {
            EnsureResources();
            StartSource();
        }

        private void OnDisable()
        {
            StopSource();
        }

        private void OnDestroy()
        {
            StopSource();
            ReleaseResources();
        }

        private void OnApplicationPause(bool pauseStatus)
        {
            if (!isActiveAndEnabled)
                return;

            if (!pauseStatus)
            {
                // Resume or start camera after returning from Android background / system permission dialog
                if (_activeSource == ActiveSourceKind.None)
                {
                    StartSource();
                }
                else if (_activeSource == ActiveSourceKind.WebCam && _webCamTexture != null && !_webCamTexture.isPlaying)
                {
                    try
                    {
                        _webCamTexture.Play();
                        _webCamStartTimestamp = Time.unscaledTime;
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[CameraFrameProvider] WebCam resume failed, restarting source: {ex.Message}");
                        StopSource();
                        StartSource();
                    }
                }
            }
        }

        private void Update()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (_waitingForCameraPermission && Permission.HasUserAuthorizedPermission(Permission.Camera))
            {
                _waitingForCameraPermission = false;
                StartSource();
            }
#endif

            if (IsProcessingPaused)
                return;

            switch (_activeSource)
            {
                case ActiveSourceKind.WebCam:
                    UpdateWebCamStream();
                    break;

                case ActiveSourceKind.Video:
                    if (_videoPlayer != null && _videoPlayer.isPlaying && _videoRT != null)
                    {
                        long currentFrame = _videoPlayer.frame;
                        if (currentFrame != _lastVideoFrame)
                        {
                            _lastVideoFrame = currentFrame;
                            _sourceWidth = _videoRT.width;
                            _sourceHeight = _videoRT.height;
                            BlitToSquareFrame(_videoRT, _sourceWidth, _sourceHeight, 0f, mirrorHorizontally, false);
                        }
                    }
                    break;

                case ActiveSourceKind.StaticTexture:
                    if (testStaticTexture != null)
                    {
                        _sourceWidth = testStaticTexture.width;
                        _sourceHeight = testStaticTexture.height;
                        BlitToSquareFrame(testStaticTexture, _sourceWidth, _sourceHeight, 0f, mirrorHorizontally, false);
                    }
                    break;
            }
        }

        private void UpdateWebCamStream()
        {
            if (_webCamTexture == null)
                return;

            bool validDimensions = _webCamTexture.isPlaying && _webCamTexture.width > 16 && _webCamTexture.height > 16;
            if (!validDimensions)
            {
                // Watchdog: if Android Camera2 rejects 1280x720@30 or a multi-lens device stalls at 16x16,
                // automatically retry with native hardware default resolution and then alternate camera index.
                if ((Time.unscaledTime - _webCamStartTimestamp) > 2.5f && _androidFallbackAttempts < 3)
                {
                    _androidFallbackAttempts++;
                    _usingDefaultWebCamResolution = true;

                    WebCamDevice[] devices = WebCamTexture.devices;
                    if (_androidFallbackAttempts >= 2 && devices != null && devices.Length > 1)
                    {
                        int nextSameFacing = -1;
                        for (int offset = 1; offset < devices.Length; offset++)
                        {
                            int candidate = (_activeWebCamDeviceIndex + offset) % devices.Length;
                            if (devices[candidate].isFrontFacing == preferFrontCamera)
                            {
                                nextSameFacing = candidate;
                                break;
                            }
                        }

                        preferredWebCamIndex = nextSameFacing >= 0
                            ? nextSameFacing
                            : (_activeWebCamDeviceIndex + 1) % devices.Length;
                        preferFrontCamera = devices[preferredWebCamIndex].isFrontFacing;
                        _useExplicitDeviceIndex = true;
                    }

                    Debug.LogWarning($"[CameraFrameProvider] WebCam initialization stalled ({_webCamTexture.width}x{_webCamTexture.height}), fallback attempt #{_androidFallbackAttempts}...");
                    StopSource();
                    StartSource();
                }
                return;
            }

            _androidFallbackAttempts = 0;

            bool shouldProcessFrame = _webCamTexture.didUpdateThisFrame;
#if UNITY_ANDROID && !UNITY_EDITOR
            // Workaround for Unity Android Vulkan bug where WebCamTexture.didUpdateThisFrame can stay false
            float minInterval = 1f / Mathf.Max(15, requestedFps);
            if (!shouldProcessFrame && (Time.unscaledTime - _lastWebCamProcessTime) >= minInterval)
            {
                shouldProcessFrame = true;
            }
#endif

            if (shouldProcessFrame)
            {
                _lastWebCamProcessTime = Time.unscaledTime;
                ProcessWebCamFrame();
            }
        }

        /// <summary>
        /// Sets front vs rear camera preference (e.g. from Settings UI) and optionally restarts the active stream.
        /// Preserves TestVideoOrTexture playback (never mirrors test clips) and explicit external WebCam indices on startup.
        /// </summary>
        public void SetPreferFrontCamera(bool front, bool restartIfNeeded = true)
        {
            if (sourceMode == InputSourceMode.TestVideoOrTexture)
                return;

            // On startup (restartIfNeeded == false), preserve explicit external webcam selection (e.g. iVCam on PC)
            if (!restartIfNeeded && preferredWebCamIndex > 0 && !preferFrontCamera)
                return;

            bool changed = (preferFrontCamera != front) || (mirrorHorizontally != front);
            preferFrontCamera = front;
            mirrorHorizontally = front;
            if (changed)
            {
                _useExplicitDeviceIndex = false;
            }

            if (_activeSource == ActiveSourceKind.ARCamera && arCameraManager != null)
            {
                CameraFacingDirection desiredFacing = front ? CameraFacingDirection.User : CameraFacingDirection.World;
                if (arCameraManager.requestedFacingDirection != desiredFacing)
                {
                    arCameraManager.requestedFacingDirection = desiredFacing;
                    _hasNewFrame = false;
                }
                return;
            }

            if (restartIfNeeded && changed && isActiveAndEnabled)
            {
                _usingDefaultWebCamResolution = false;
                _androidFallbackAttempts = 0;
                StopSource();
                StartSource();
            }
        }

        /// <summary>
        /// Ensures an input stream is active (re-prompting for Android Camera permission if not yet granted).
        /// </summary>
        public void EnsureRunning()
        {
            if (!isActiveAndEnabled)
                return;

            EnsureResources();

            if (_activeSource == ActiveSourceKind.None)
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                if (!Permission.HasUserAuthorizedPermission(Permission.Camera))
                {
                    _cameraPermissionRequested = false;
                }
#endif
                StartSource();
            }
            else if (_activeSource == ActiveSourceKind.WebCam && _webCamTexture != null && !_webCamTexture.isPlaying)
            {
                StopSource();
                StartSource();
            }
        }

        /// <summary>
        /// Cycles to the next available WebCam device at runtime (useful on laptops with front/rear or USB cameras).
        /// </summary>
        public void SwitchToNextWebCam()
        {
            WebCamDevice[] devices = WebCamTexture.devices;
            if (devices == null || devices.Length <= 1)
                return;

            int baseIndex = (_activeSource == ActiveSourceKind.WebCam) ? _activeWebCamDeviceIndex : preferredWebCamIndex;
            preferredWebCamIndex = (baseIndex + 1) % devices.Length;
            preferFrontCamera = devices[preferredWebCamIndex].isFrontFacing;
            _useExplicitDeviceIndex = true;
            _usingDefaultWebCamResolution = false;
            _androidFallbackAttempts = 0;
            StopSource();
            sourceMode = InputSourceMode.WebCam;
            StartSource();
        }

        /// <summary>
        /// Consumes the new-frame flag so BlazePose inference runs only when a fresh camera frame arrives.
        /// </summary>
        public bool TryConsumeNewFrame(out RenderTexture squareFrame)
        {
            if (_hasNewFrame && IsReady)
            {
                _hasNewFrame = false;
                squareFrame = _squareFrameRT;
                return true;
            }

            squareFrame = null;
            return false;
        }

        /// <summary>
        /// Maps a Top-Left normalized coordinate [0, 1] in the square letterboxed texture
        /// back to un-padded camera image normalized Top-Left coordinates [0, 1].
        /// </summary>
        public Vector2 SquareToCameraNormalized(Vector2 squareTopLeft)
        {
            float sx = Mathf.Max(0.0001f, _letterboxScaleOffset.x);
            float sy = Mathf.Max(0.0001f, _letterboxScaleOffset.y);
            float cx = (squareTopLeft.x - _letterboxScaleOffset.z) / sx;
            float cy = (squareTopLeft.y - _letterboxScaleOffset.w) / sy;
            return new Vector2(cx, cy);
        }

        private void EnsureResources()
        {
            if (preprocessShader == null)
            {
                preprocessShader = Shader.Find("Hidden/RehabTrainer/BlazePosePreprocess");
            }

            if (_preprocessMaterial == null && preprocessShader != null)
            {
                _preprocessMaterial = new Material(preprocessShader)
                {
                    hideFlags = HideFlags.HideAndDontSave
                };
            }

            int effectiveSquareSize = squareFrameSize;
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            // Cap mobile square frame RT to 448x448: sharp fullscreen preview with lower GPU bandwidth
            effectiveSquareSize = Mathf.Min(squareFrameSize, 448);
#endif

            if (_squareFrameRT == null || _squareFrameRT.width != effectiveSquareSize)
            {
                if (_squareFrameRT != null)
                {
                    _squareFrameRT.Release();
                    Destroy(_squareFrameRT);
                }

                _squareFrameRT = new RenderTexture(effectiveSquareSize, effectiveSquareSize, 0, RenderTextureFormat.ARGB32)
                {
                    name = "BlazePose_SquareCameraFrame",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    useMipMap = false,
                    autoGenerateMips = false
                };
                _squareFrameRT.Create();
            }
        }

        private void ReleaseResources()
        {
            if (_rawWebCamCopyRT != null)
            {
                _rawWebCamCopyRT.Release();
                Destroy(_rawWebCamCopyRT);
                _rawWebCamCopyRT = null;
            }

            if (_squareFrameRT != null)
            {
                _squareFrameRT.Release();
                Destroy(_squareFrameRT);
                _squareFrameRT = null;
            }

            if (_videoRT != null)
            {
                _videoRT.Release();
                Destroy(_videoRT);
                _videoRT = null;
            }

            if (_arCpuTexture != null)
            {
                Destroy(_arCpuTexture);
                _arCpuTexture = null;
            }

            if (_preprocessMaterial != null)
            {
                Destroy(_preprocessMaterial);
                _preprocessMaterial = null;
            }
        }

        private void StartSource()
        {
            if (_activeSource != ActiveSourceKind.None)
                return;

            if (arCameraManager == null)
            {
                arCameraManager = FindFirstObjectByType<ARCameraManager>();
            }

            if (sourceMode == InputSourceMode.TestVideoOrTexture)
            {
                if (!TryStartTestMedia())
                {
                    ActiveCameraName = "No Test Video/Texture Assigned";
                    Debug.LogWarning("[CameraFrameProvider] TestVideoOrTexture mode selected, but no testVideoClip or testStaticTexture is assigned.");
                }
                return;
            }

            if (ShouldUseARCamera() && arCameraManager != null)
            {
                arCameraManager.requestedFacingDirection = preferFrontCamera
                    ? CameraFacingDirection.User
                    : CameraFacingDirection.World;
                arCameraManager.frameReceived += OnARCameraFrameReceived;
                _activeSource = ActiveSourceKind.ARCamera;
                ActiveCameraName = "ARCameraManager (ARCore)";
                Debug.Log($"[CameraFrameProvider] Started ARCameraManager input stream (facing={arCameraManager.requestedFacingDirection}).");
                return;
            }

            if (TryStartWebCam())
                return;

            // Fallback to test video/texture if PC has no physical webcam attached
            if (TryStartTestMedia())
            {
                Debug.Log("[CameraFrameProvider] No WebCam found — using fallback Test Video/Texture.");
                return;
            }

            if (!_waitingForCameraPermission)
            {
                ActiveCameraName = "No WebCam Detected";
                Debug.LogWarning("[CameraFrameProvider] No WebCam device found. Plug in a webcam or assign a Test Video Clip / Static Texture in the Inspector.");
            }
        }

        private void StopSource()
        {
            switch (_activeSource)
            {
                case ActiveSourceKind.ARCamera:
                    if (arCameraManager != null)
                        arCameraManager.frameReceived -= OnARCameraFrameReceived;
                    break;

                case ActiveSourceKind.WebCam:
                    if (_webCamTexture != null)
                    {
                        if (_webCamTexture.isPlaying)
                            _webCamTexture.Stop();
                        Destroy(_webCamTexture);
                        _webCamTexture = null;
                    }
                    break;

                case ActiveSourceKind.Video:
                    if (_videoPlayer != null)
                    {
                        _videoPlayer.Stop();
                        Destroy(_videoPlayer);
                        _videoPlayer = null;
                    }
                    break;
            }

            _activeSource = ActiveSourceKind.None;
            _hasNewFrame = false;
        }

        private bool ShouldUseARCamera()
        {
            if (sourceMode == InputSourceMode.ARCamera)
                return true;
            if (sourceMode == InputSourceMode.WebCam)
                return false;

#if UNITY_ANDROID || UNITY_IOS
            if (!Application.isEditor && arCameraManager != null && arCameraManager.enabled && arCameraManager.gameObject.activeInHierarchy)
                return true;
#endif
            return false;
        }

        private bool TryStartWebCam()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(Permission.Camera))
            {
                _waitingForCameraPermission = true;
                ActiveCameraName = "Permesso Fotocamera Mancante";
                if (!_cameraPermissionRequested)
                {
                    _cameraPermissionRequested = true;
                    Permission.RequestUserPermission(Permission.Camera);
                }
                return false;
            }
#endif

            WebCamDevice[] devices = WebCamTexture.devices;
            if (devices == null || devices.Length == 0)
                return false;

            int startIndex = Mathf.Clamp(preferredWebCamIndex, 0, devices.Length - 1);
            int chosenIndex = startIndex;
            if (!_useExplicitDeviceIndex)
            {
                for (int offset = 0; offset < devices.Length; offset++)
                {
                    int idx = (startIndex + offset) % devices.Length;
                    if (devices[idx].isFrontFacing == preferFrontCamera)
                    {
                        chosenIndex = idx;
                        break;
                    }
                }
            }

            _activeWebCamDeviceIndex = chosenIndex;
            string deviceName = devices[chosenIndex].name;

#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            mirrorHorizontally = devices[chosenIndex].isFrontFacing;
#endif

            try
            {
                if (_usingDefaultWebCamResolution)
                {
                    _webCamTexture = new WebCamTexture(deviceName);
                }
                else
                {
                    int targetW = requestedWidth;
                    int targetH = requestedHeight;
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
                    // Use 16:9 widescreen 854x480 on mobile: ~55% fewer pixels than 720p while preserving full 16:9 landscape FOV (no black side bars)
                    targetW = Mathf.Min(requestedWidth, 854);
                    targetH = Mathf.Min(requestedHeight, 480);
#endif
                    _webCamTexture = new WebCamTexture(deviceName, targetW, targetH, requestedFps);
                }
                _webCamTexture.Play();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[CameraFrameProvider] Requested WebCam settings failed ({ex.Message}), retrying with native default resolution.");
                _usingDefaultWebCamResolution = true;
                _webCamTexture = new WebCamTexture(deviceName);
                _webCamTexture.Play();
            }

            _webCamStartTimestamp = Time.unscaledTime;
            _lastWebCamProcessTime = 0f;
            _activeSource = ActiveSourceKind.WebCam;
            ActiveCameraName = $"WebCam: {deviceName}";
            Debug.Log($"[CameraFrameProvider] Started WebCam '{deviceName}' (defaultRes={_usingDefaultWebCamResolution}).");
            return true;
        }

        private bool TryStartTestMedia()
        {
            if (testVideoClip != null)
            {
                int vidW = Mathf.Max(256, (int)testVideoClip.width);
                int vidH = Mathf.Max(256, (int)testVideoClip.height);

                if (_videoRT != null)
                {
                    _videoRT.Release();
                    Destroy(_videoRT);
                }

                _videoRT = new RenderTexture(vidW, vidH, 0, RenderTextureFormat.ARGB32)
                {
                    name = "BlazePose_TestVideoRT"
                };
                _videoRT.Create();

                _videoPlayer = gameObject.AddComponent<VideoPlayer>();
                _videoPlayer.playOnAwake = false;
                _videoPlayer.source = VideoSource.VideoClip;
                _videoPlayer.clip = testVideoClip;
                _videoPlayer.isLooping = true;
                _videoPlayer.renderMode = VideoRenderMode.RenderTexture;
                _videoPlayer.targetTexture = _videoRT;
                _videoPlayer.audioOutputMode = VideoAudioOutputMode.None;
                _videoPlayer.Play();

                _activeSource = ActiveSourceKind.Video;
                ActiveCameraName = $"VideoClip: {testVideoClip.name}";
                return true;
            }

            if (testStaticTexture != null)
            {
                _activeSource = ActiveSourceKind.StaticTexture;
                ActiveCameraName = $"Texture: {testStaticTexture.name}";
                return true;
            }

            return false;
        }

        private void ProcessWebCamFrame()
        {
            int rawW = _webCamTexture.width;
            int rawH = _webCamTexture.height;
            int rotAngle = _webCamTexture.videoRotationAngle;
            bool flipY = _webCamTexture.videoVerticallyMirrored;

            bool swapped = (rotAngle == 90 || rotAngle == 270);
            _sourceWidth = swapped ? rawH : rawW;
            _sourceHeight = swapped ? rawW : rawH;

            // Convert Android hardware external OES / Vulkan YCbCr camera texture into a standard ARGB32
            // RenderTexture using Unity's built-in Blit BEFORE sampling in our custom URP HLSL shader.
            EnsureRawWebCamCopyRT(rawW, rawH);
            Graphics.Blit(_webCamTexture, _rawWebCamCopyRT);

            float rotRad = rotAngle * Mathf.Deg2Rad;
            BlitToSquareFrame(_rawWebCamCopyRT, _sourceWidth, _sourceHeight, rotRad, mirrorHorizontally, flipY);
        }

        private void EnsureRawWebCamCopyRT(int width, int height)
        {
            if (_rawWebCamCopyRT != null && _rawWebCamCopyRT.width == width && _rawWebCamCopyRT.height == height)
                return;

            if (_rawWebCamCopyRT != null)
            {
                _rawWebCamCopyRT.Release();
                Destroy(_rawWebCamCopyRT);
            }

            _rawWebCamCopyRT = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32)
            {
                name = "BlazePose_RawWebCamCopy",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                useMipMap = false,
                autoGenerateMips = false
            };
            _rawWebCamCopyRT.Create();
        }

        private void OnARCameraFrameReceived(ARCameraFrameEventArgs args)
        {
            if (IsProcessingPaused)
                return;

            if (arCameraManager == null || !arCameraManager.TryAcquireLatestCpuImage(out XRCpuImage cpuImage))
                return;

            using (cpuImage)
            {
                int maxDim = Mathf.Max(cpuImage.width, cpuImage.height);
                float scale = maxDim > squareFrameSize ? (float)squareFrameSize / maxDim : 1f;
                int outW = Mathf.Max(16, Mathf.RoundToInt(cpuImage.width * scale));
                int outH = Mathf.Max(16, Mathf.RoundToInt(cpuImage.height * scale));

                var conversionParams = new XRCpuImage.ConversionParams
                {
                    inputRect = new RectInt(0, 0, cpuImage.width, cpuImage.height),
                    outputDimensions = new Vector2Int(outW, outH),
                    outputFormat = TextureFormat.RGBA32,
                    transformation = XRCpuImage.Transformation.MirrorY
                };

                if (_arCpuTexture == null || _arCpuTexture.width != outW || _arCpuTexture.height != outH)
                {
                    if (_arCpuTexture != null)
                        Destroy(_arCpuTexture);

                    _arCpuTexture = new Texture2D(outW, outH, TextureFormat.RGBA32, false)
                    {
                        name = "ARCamera_CpuFrame",
                        filterMode = FilterMode.Bilinear,
                        wrapMode = TextureWrapMode.Clamp
                    };
                }

                NativeArray<byte> buffer = _arCpuTexture.GetRawTextureData<byte>();
                cpuImage.Convert(conversionParams, buffer);
                _arCpuTexture.Apply(false, false);

                float rotRad = GetMobileDisplayRotationRad();
                bool swapped = Mathf.Abs(Mathf.Sin(rotRad)) > 0.5f;
                _sourceWidth = swapped ? outH : outW;
                _sourceHeight = swapped ? outW : outH;

                CameraFacingDirection activeFacing = arCameraManager.currentFacingDirection;
                bool isUserFacing = activeFacing == CameraFacingDirection.User
                                 || (activeFacing == CameraFacingDirection.None && preferFrontCamera);
                bool mirror = mirrorHorizontally && isUserFacing;
                BlitToSquareFrame(_arCpuTexture, _sourceWidth, _sourceHeight, rotRad, mirror, false);
            }
        }

        private static float GetMobileDisplayRotationRad()
        {
            switch (Screen.orientation)
            {
                case ScreenOrientation.Portrait:
                    return 90f * Mathf.Deg2Rad;
                case ScreenOrientation.PortraitUpsideDown:
                    return 270f * Mathf.Deg2Rad;
                case ScreenOrientation.LandscapeRight:
                    return 180f * Mathf.Deg2Rad;
                default:
                    return 0f;
            }
        }

        private void BlitToSquareFrame(Texture source, int orientedWidth, int orientedHeight, float rotationRad, bool flipX, bool flipY)
        {
            if (_squareFrameRT == null || source == null)
                return;

            ComputeLetterbox(orientedWidth, orientedHeight, out float sx, out float sy, out float ox, out float oy);
            _letterboxScaleOffset = new Vector4(sx, sy, ox, oy);

            if (_preprocessMaterial != null)
            {
                _preprocessMaterial.SetVector(LetterboxScaleOffsetId, _letterboxScaleOffset);
                _preprocessMaterial.SetVector(OrientParamsId, new Vector4(rotationRad, flipX ? 1f : 0f, flipY ? 1f : 0f, 0f));
                Graphics.Blit(source, _squareFrameRT, _preprocessMaterial, 0);
            }
            else
            {
                Graphics.Blit(source, _squareFrameRT);
            }

            _hasNewFrame = true;
            OnFrameUpdated?.Invoke(_squareFrameRT);
        }

        private static void ComputeLetterbox(int width, int height, out float scaleX, out float scaleY, out float offsetX, out float offsetY)
        {
            if (width <= 0 || height <= 0 || width == height)
            {
                scaleX = 1f;
                scaleY = 1f;
                offsetX = 0f;
                offsetY = 0f;
                return;
            }

            if (width > height)
            {
                scaleX = 1f;
                scaleY = (float)height / width;
                offsetX = 0f;
                offsetY = (1f - scaleY) * 0.5f;
            }
            else
            {
                scaleX = (float)width / height;
                scaleY = 1f;
                offsetX = (1f - scaleX) * 0.5f;
                offsetY = 0f;
            }
        }
    }
}
