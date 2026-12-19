using RehabTrainer.Core;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace RehabTrainer.AI
{
    /// <summary>
    /// Self-contained visual debugger and benchmark HUD for Test_AI.unity (Role A).
    /// Subscribes to PosePipelineController.OnPoseFrameReady (validating the shared PoseFrame contract)
    /// and renders:
    ///   1. 3D BlazePose skeleton (33 spheres + anatomical LineRenderers) in Unity World space
    ///   2. Live camera preview + 2D keypoint &amp; skeleton overlay + Stage 2 256x256 ROI crop thumbnail
    ///   3. Interactive HUD with FPS, inference latency (ms), GPU/CPU toggle, One-Euro Filter toggle,
    ///      spatial jitter (mm), and sample 3D joint angles (Knee / Elbow) for instant validation.
    /// </summary>
    public class TestAIDebugView : MonoBehaviour
    {
        private static readonly (PoseLandmark a, PoseLandmark b)[] SkeletonBones =
        {
            // Torso
            (PoseLandmark.LeftShoulder,  PoseLandmark.RightShoulder),
            (PoseLandmark.LeftShoulder,  PoseLandmark.LeftHip),
            (PoseLandmark.RightShoulder, PoseLandmark.RightHip),
            (PoseLandmark.LeftHip,       PoseLandmark.RightHip),

            // Left Arm
            (PoseLandmark.LeftShoulder,  PoseLandmark.LeftElbow),
            (PoseLandmark.LeftElbow,     PoseLandmark.LeftWrist),
            (PoseLandmark.LeftWrist,     PoseLandmark.LeftIndex),
            (PoseLandmark.LeftWrist,     PoseLandmark.LeftThumb),
            (PoseLandmark.LeftWrist,     PoseLandmark.LeftPinky),

            // Right Arm
            (PoseLandmark.RightShoulder, PoseLandmark.RightElbow),
            (PoseLandmark.RightElbow,    PoseLandmark.RightWrist),
            (PoseLandmark.RightWrist,    PoseLandmark.RightIndex),
            (PoseLandmark.RightWrist,    PoseLandmark.RightThumb),
            (PoseLandmark.RightWrist,    PoseLandmark.RightPinky),

            // Left Leg
            (PoseLandmark.LeftHip,       PoseLandmark.LeftKnee),
            (PoseLandmark.LeftKnee,      PoseLandmark.LeftAnkle),
            (PoseLandmark.LeftAnkle,     PoseLandmark.LeftHeel),
            (PoseLandmark.LeftAnkle,     PoseLandmark.LeftFootIndex),
            (PoseLandmark.LeftHeel,      PoseLandmark.LeftFootIndex),

            // Right Leg
            (PoseLandmark.RightHip,      PoseLandmark.RightKnee),
            (PoseLandmark.RightKnee,     PoseLandmark.RightAnkle),
            (PoseLandmark.RightAnkle,    PoseLandmark.RightHeel),
            (PoseLandmark.RightAnkle,    PoseLandmark.RightFootIndex),
            (PoseLandmark.RightHeel,     PoseLandmark.RightFootIndex),

            // Simple head/face orientation lines
            (PoseLandmark.LeftEar,       PoseLandmark.LeftEye),
            (PoseLandmark.LeftEye,       PoseLandmark.Nose),
            (PoseLandmark.Nose,          PoseLandmark.RightEye),
            (PoseLandmark.RightEye,      PoseLandmark.RightEar)
        };

        [Header("Pipeline Reference")]
        [SerializeField] private PosePipelineController pipeline;

        [Header("3D Skeleton Appearance")]
        [SerializeField, Range(0.01f, 0.08f)] private float jointRadius = 0.032f;
        [SerializeField, Range(0.004f, 0.04f)] private float boneWidth = 0.014f;
        [SerializeField, Range(0.05f, 0.9f)] private float minDisplayVisibility = 0.35f;
        [SerializeField] private bool showFaceJoints = true;

        [Header("HUD & 2D Preview")]
        [SerializeField] private bool showHud = true;
        [SerializeField] private bool show2DOverlay = true;
        [SerializeField, Range(180, 480)] private int previewSizePx = 280;

        private GameObject _skeletonRoot;
        private Transform[] _jointTransforms;
        private Renderer[] _jointRenderers;
        private LineRenderer[] _boneLines;

        private Material _highConfJointMat;
        private Material _medConfJointMat;
        private Material _boneMat;
        private Texture2D _whiteTex;

        private GUIStyle _boxStyle;
        private GUIStyle _titleStyle;
        private GUIStyle _labelStyle;
        private GUIStyle _buttonStyle;

        private PoseFrame _lastFrame;
        private int _receivedFrameCount;

        private void Awake()
        {
            if (pipeline == null)
            {
                pipeline = FindFirstObjectByType<PosePipelineController>();
            }

            _whiteTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            _whiteTex.SetPixel(0, 0, Color.white);
            _whiteTex.Apply();

            Build3DSkeleton();
        }

        private void OnEnable()
        {
            if (pipeline != null)
            {
                pipeline.OnPoseFrameReady += HandlePoseFrame;
            }
        }

        private void OnDisable()
        {
            if (pipeline != null)
            {
                pipeline.OnPoseFrameReady -= HandlePoseFrame;
            }
        }

        private void OnDestroy()
        {
            if (_highConfJointMat != null) Destroy(_highConfJointMat);
            if (_medConfJointMat != null) Destroy(_medConfJointMat);
            if (_boneMat != null) Destroy(_boneMat);
            if (_whiteTex != null) Destroy(_whiteTex);
        }

        private void Update()
        {
            HandleKeyboardShortcuts();
        }

        private void HandlePoseFrame(PoseFrame frame)
        {
            _lastFrame = frame;
            _receivedFrameCount++;
            Update3DSkeleton(frame);
        }

        private void Build3DSkeleton()
        {
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlit == null)
                unlit = Shader.Find("Sprites/Default");

            _highConfJointMat = new Material(unlit) { color = new Color(0.15f, 0.92f, 0.85f, 1f) };
            _medConfJointMat = new Material(unlit) { color = new Color(1.00f, 0.76f, 0.18f, 1f) };
            _boneMat = new Material(unlit) { color = new Color(0.90f, 0.97f, 1.00f, 0.95f) };

            _skeletonRoot = new GameObject("TestAI_3DSkeleton");
            _skeletonRoot.transform.SetParent(transform, false);

            _jointTransforms = new Transform[PoseFrame.LandmarkCount];
            _jointRenderers = new Renderer[PoseFrame.LandmarkCount];

            for (int i = 0; i < PoseFrame.LandmarkCount; i++)
            {
                GameObject sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                sphere.name = $"Joint_{i}_{(PoseLandmark)i}";
                sphere.transform.SetParent(_skeletonRoot.transform, false);

                Collider col = sphere.GetComponent<Collider>();
                if (col != null) Destroy(col);

                float scale = (i <= (int)PoseLandmark.MouthRight) ? jointRadius * 1.3f : jointRadius * 2.0f;
                sphere.transform.localScale = Vector3.one * scale;

                Renderer rend = sphere.GetComponent<Renderer>();
                if (rend != null)
                {
                    rend.sharedMaterial = _highConfJointMat;
                    rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    rend.receiveShadows = false;
                }

                sphere.SetActive(false);
                _jointTransforms[i] = sphere.transform;
                _jointRenderers[i] = rend;
            }

            _boneLines = new LineRenderer[SkeletonBones.Length];
            for (int i = 0; i < SkeletonBones.Length; i++)
            {
                GameObject boneObj = new GameObject($"Bone_{SkeletonBones[i].a}_{SkeletonBones[i].b}");
                boneObj.transform.SetParent(_skeletonRoot.transform, false);

                LineRenderer lr = boneObj.AddComponent<LineRenderer>();
                lr.positionCount = 2;
                lr.useWorldSpace = true;
                lr.startWidth = boneWidth;
                lr.endWidth = boneWidth;
                lr.numCapVertices = 4;
                lr.sharedMaterial = _boneMat;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.enabled = false;

                _boneLines[i] = lr;
            }
        }

        private void Update3DSkeleton(PoseFrame frame)
        {
            if (!frame.IsValid)
            {
                for (int i = 0; i < _jointTransforms.Length; i++)
                    _jointTransforms[i].gameObject.SetActive(false);
                for (int i = 0; i < _boneLines.Length; i++)
                    _boneLines[i].enabled = false;
                return;
            }

            for (int i = 0; i < PoseFrame.LandmarkCount; i++)
            {
                bool isFace = i <= (int)PoseLandmark.MouthRight;
                float vis = frame.visibility[i];
                bool show = (!isFace || showFaceJoints) && vis >= minDisplayVisibility;

                GameObject go = _jointTransforms[i].gameObject;
                if (go.activeSelf != show)
                    go.SetActive(show);

                if (show)
                {
                    _jointTransforms[i].position = frame.landmarks[i];
                    if (_jointRenderers[i] != null)
                    {
                        _jointRenderers[i].sharedMaterial = vis >= 0.65f ? _highConfJointMat : _medConfJointMat;
                    }
                }
            }

            for (int i = 0; i < SkeletonBones.Length; i++)
            {
                int a = (int)SkeletonBones[i].a;
                int b = (int)SkeletonBones[i].b;
                bool active = _jointTransforms[a].gameObject.activeSelf && _jointTransforms[b].gameObject.activeSelf;

                LineRenderer lr = _boneLines[i];
                if (lr.enabled != active)
                    lr.enabled = active;

                if (active)
                {
                    lr.SetPosition(0, frame.landmarks[a]);
                    lr.SetPosition(1, frame.landmarks[b]);
                }
            }
        }

        private void HandleKeyboardShortcuts()
        {
            if (pipeline == null)
                return;

#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            if (kb == null)
                return;

            if (kb.fKey.wasPressedThisFrame)
                pipeline.EnableSmoothing = !pipeline.EnableSmoothing;
            if (kb.gKey.wasPressedThisFrame)
                pipeline.SetPreferGpu(!pipeline.PreferGpu);
            if (kb.tKey.wasPressedThisFrame)
                pipeline.UseRoiTracking = !pipeline.UseRoiTracking;
            if (kb.mKey.wasPressedThisFrame && pipeline.CameraProvider != null)
                pipeline.CameraProvider.MirrorHorizontally = !pipeline.CameraProvider.MirrorHorizontally;
            if (kb.cKey.wasPressedThisFrame && pipeline.CameraProvider != null)
                pipeline.CameraProvider.SwitchToNextWebCam();
            if (kb.hKey.wasPressedThisFrame)
                showHud = !showHud;
#else
            if (Input.GetKeyDown(KeyCode.F))
                pipeline.EnableSmoothing = !pipeline.EnableSmoothing;
            if (Input.GetKeyDown(KeyCode.G))
                pipeline.SetPreferGpu(!pipeline.PreferGpu);
            if (Input.GetKeyDown(KeyCode.T))
                pipeline.UseRoiTracking = !pipeline.UseRoiTracking;
            if (Input.GetKeyDown(KeyCode.M) && pipeline.CameraProvider != null)
                pipeline.CameraProvider.MirrorHorizontally = !pipeline.CameraProvider.MirrorHorizontally;
            if (Input.GetKeyDown(KeyCode.C) && pipeline.CameraProvider != null)
                pipeline.CameraProvider.SwitchToNextWebCam();
            if (Input.GetKeyDown(KeyCode.H))
                showHud = !showHud;
#endif
        }

        private void EnsureGuiStyles()
        {
            if (_boxStyle != null)
                return;

            _boxStyle = new GUIStyle(GUI.skin.box)
            {
                padding = new RectOffset(12, 12, 10, 10)
            };

            _titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color(0.25f, 0.95f, 0.88f) }
            };

            _labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                richText = true,
                normal = { textColor = Color.white }
            };

            _buttonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold
            };
        }

        private void OnGUI()
        {
            if (!showHud || pipeline == null)
                return;

            EnsureGuiStyles();

            const float margin = 14f;
            float previewSize = previewSizePx;

            // 1. Left Panel: Camera Feed + 2D Landmarks Overlay + ROI Thumbnail
            CameraFrameProvider cam = pipeline.CameraProvider;
            Rect previewRect = new Rect(margin, margin, previewSize, previewSize);
            DrawSolidRect(new Rect(previewRect.x - 2, previewRect.y - 2, previewRect.width + 4, previewRect.height + 4), new Color(0.08f, 0.10f, 0.14f, 0.92f));

            if (cam != null && cam.SquareFrameTexture != null)
            {
                GUI.DrawTexture(previewRect, cam.SquareFrameTexture, ScaleMode.StretchToFill, false);

                if (show2DOverlay && _lastFrame.IsValid)
                {
                    Draw2DSkeletonOverlay(previewRect, pipeline.SquareImageLandmarks2D, _lastFrame.visibility);
                }

                if (show2DOverlay && pipeline.CurrentRoi.isValid)
                {
                    DrawRoiCenterMarker(previewRect, pipeline.CurrentRoi);
                }
            }

            // Stage 2 256x256 cropped ROI thumbnail under main camera preview
            RenderTexture roiTex = pipeline.CurrentRoiCropTexture;
            if (roiTex != null)
            {
                float roiPreviewSize = 124f;
                Rect roiRect = new Rect(margin, previewRect.yMax + 10f, roiPreviewSize, roiPreviewSize);
                DrawSolidRect(new Rect(roiRect.x - 2, roiRect.y - 2, roiRect.width + 4, roiRect.height + 4), new Color(0.08f, 0.10f, 0.14f, 0.92f));
                GUI.DrawTexture(roiRect, roiTex, ScaleMode.StretchToFill, false);
                GUI.Label(new Rect(roiRect.x + 4, roiRect.y + 2, 120, 20), "<b>ROI 256x256</b>", _labelStyle);
            }

            // 2. Top-Right Panel: Telemetry, PoseFrame Contract Diagnostics & Interactive Controls
            float panelWidth = 350f;
            float panelHeight = 355f;
            Rect infoRect = new Rect(Screen.width - panelWidth - margin, margin, panelWidth, panelHeight);
            DrawSolidRect(infoRect, new Color(0.07f, 0.09f, 0.13f, 0.88f));

            GUILayout.BeginArea(new Rect(infoRect.x + 12, infoRect.y + 10, infoRect.width - 24, infoRect.height - 20));
            GUILayout.Label("Rehab TrA.I.ner — Ruolo A (AI Pipeline)", _titleStyle);
            GUILayout.Space(4);

            string camName = cam != null ? cam.ActiveCameraName : "Missing CameraProvider";
            bool detected = _lastFrame.isDetected;
            string statusColor = detected ? "#38F2A6" : "#FFB347";
            string statusText = detected ? $"DETECTED ({pipeline.LatestPoseScore * 100f:0}%)" : "SEARCHING PERSON...";

            GUILayout.Label($"<b>Source:</b> {camName}", _labelStyle);
            GUILayout.Label($"<b>Pose Status:</b> <color={statusColor}>{statusText}</color>", _labelStyle);
            GUILayout.Label($"<b>Backend:</b> {(_lastFrame.usedGpu ? "<color=#4DD0E1>GPUCompute</color>" : "<color=#FFD54F>CPU</color>")}  |  <b>Frames:</b> {_receivedFrameCount}", _labelStyle);
            GUILayout.Label($"<b>FPS:</b> {pipeline.SmoothedFps:0.0}  |  <b>Inference:</b> {pipeline.SmoothedInferenceMs:0.1} ms", _labelStyle);
            GUILayout.Label($"<b>1€ Filter:</b> {(pipeline.EnableSmoothing ? "<color=#38F2A6>ON</color>" : "<color=#FF6B6B>OFF (Raw)</color>")}  |  <b>Jitter:</b> {pipeline.SpatialJitterMm:0.1} mm", _labelStyle);
            GUILayout.Label($"<b>Mode:</b> {(pipeline.UseRoiTracking ? "ROI Tracking" : "Full 2-Stage Every Frame")}", _labelStyle);

            if (detected)
            {
                float leftKnee = ComputeJointAngleDeg(_lastFrame, PoseLandmark.LeftHip, PoseLandmark.LeftKnee, PoseLandmark.LeftAnkle);
                float rightKnee = ComputeJointAngleDeg(_lastFrame, PoseLandmark.RightHip, PoseLandmark.RightKnee, PoseLandmark.RightAnkle);
                float leftElbow = ComputeJointAngleDeg(_lastFrame, PoseLandmark.LeftShoulder, PoseLandmark.LeftElbow, PoseLandmark.LeftWrist);
                GUILayout.Label($"<b>3D Angles Check:</b> Knee L {leftKnee:0}° / R {rightKnee:0}° | Elbow L {leftElbow:0}°", _labelStyle);
            }
            else
            {
                GUILayout.Label("<b>3D Angles Check:</b> <i>Inquadra il corpo nella webcam</i>", _labelStyle);
            }

            GUILayout.Space(8);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button($"[F] 1€ Filter: {(pipeline.EnableSmoothing ? "ON" : "OFF")}", _buttonStyle, GUILayout.Height(28)))
            {
                pipeline.EnableSmoothing = !pipeline.EnableSmoothing;
            }
            if (GUILayout.Button($"[G] {(pipeline.PreferGpu ? "GPU" : "CPU")}", _buttonStyle, GUILayout.Height(28)))
            {
                pipeline.SetPreferGpu(!pipeline.PreferGpu);
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button($"[T] ROI Track: {(pipeline.UseRoiTracking ? "ON" : "OFF")}", _buttonStyle, GUILayout.Height(28)))
            {
                pipeline.UseRoiTracking = !pipeline.UseRoiTracking;
            }
            if (cam != null && GUILayout.Button($"[M] Mirror: {(cam.MirrorHorizontally ? "ON" : "OFF")}", _buttonStyle, GUILayout.Height(28)))
            {
                cam.MirrorHorizontally = !cam.MirrorHorizontally;
            }
            GUILayout.EndHorizontal();

            if (cam != null && WebCamTexture.devices != null && WebCamTexture.devices.Length > 1)
            {
                if (GUILayout.Button("[C] Switch WebCam Device", _buttonStyle, GUILayout.Height(26)))
                {
                    cam.SwitchToNextWebCam();
                }
            }

            GUILayout.EndArea();
        }

        private void Draw2DSkeletonOverlay(Rect rect, Vector2[] pts2D, float[] vis)
        {
            if (pts2D == null || vis == null)
                return;

            // Bones
            Color boneCol = new Color(0.20f, 0.95f, 0.85f, 0.85f);
            for (int i = 0; i < SkeletonBones.Length; i++)
            {
                int a = (int)SkeletonBones[i].a;
                int b = (int)SkeletonBones[i].b;
                if (vis[a] < minDisplayVisibility || vis[b] < minDisplayVisibility)
                    continue;

                Vector2 pa = new Vector2(rect.x + pts2D[a].x * rect.width, rect.y + pts2D[a].y * rect.height);
                Vector2 pb = new Vector2(rect.x + pts2D[b].x * rect.width, rect.y + pts2D[b].y * rect.height);
                DrawLine2D(pa, pb, 2f, boneCol);
            }

            // Keypoints
            for (int i = 0; i < PoseFrame.LandmarkCount; i++)
            {
                if (vis[i] < minDisplayVisibility)
                    continue;

                float px = rect.x + pts2D[i].x * rect.width;
                float py = rect.y + pts2D[i].y * rect.height;
                Color c = vis[i] >= 0.65f ? new Color(0.22f, 1.0f, 0.55f, 1f) : new Color(1.0f, 0.80f, 0.20f, 1f);
                DrawSolidRect(new Rect(px - 3f, py - 3f, 6f, 6f), c);
            }
        }

        private void DrawRoiCenterMarker(Rect rect, PoseRoi roi)
        {
            float cx = rect.x + roi.center.x * rect.width;
            float cy = rect.y + roi.center.y * rect.height;
            DrawSolidRect(new Rect(cx - 4f, cy - 1f, 8f, 2f), new Color(1f, 0.35f, 0.35f, 0.9f));
            DrawSolidRect(new Rect(cx - 1f, cy - 4f, 2f, 8f), new Color(1f, 0.35f, 0.35f, 0.9f));
        }

        private void DrawSolidRect(Rect rect, Color color)
        {
            Color prev = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, _whiteTex);
            GUI.color = prev;
        }

        private void DrawLine2D(Vector2 p1, Vector2 p2, float thickness, Color color)
        {
            Vector2 delta = p2 - p1;
            float length = delta.magnitude;
            if (length < 1f)
                return;

            float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
            Matrix4x4 savedMatrix = GUI.matrix;
            Color savedColor = GUI.color;

            GUI.color = color;
            GUIUtility.RotateAroundPivot(angle, p1);
            GUI.DrawTexture(new Rect(p1.x, p1.y - thickness * 0.5f, length, thickness), _whiteTex);

            GUI.matrix = savedMatrix;
            GUI.color = savedColor;
        }

        private static float ComputeJointAngleDeg(PoseFrame frame, PoseLandmark a, PoseLandmark b, PoseLandmark c)
        {
            Vector3 pa = frame.GetLandmark(a);
            Vector3 pb = frame.GetLandmark(b);
            Vector3 pc = frame.GetLandmark(c);
            Vector3 ba = pa - pb;
            Vector3 bc = pc - pb;
            if (ba.sqrMagnitude < 1e-6f || bc.sqrMagnitude < 1e-6f)
                return 0f;
            return Vector3.Angle(ba, bc);
        }
    }
}
