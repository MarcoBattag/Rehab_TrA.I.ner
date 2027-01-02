using RehabTrainer.Core;
using UnityEngine;

namespace RehabTrainer.AR_UI
{
    /// <summary>
    /// Displays, positions, and orients a 3D corrective directional arrow at
    /// ExerciseFeedback.errorWorldPos pointing along ExerciseFeedback.correctionDir
    /// whenever ExerciseFeedback.hasError is true.
    /// Automatically builds a clean URP-compatible 3D arrow if no custom prefab is assigned.
    /// </summary>
    public class CorrectionArrowController : MonoBehaviour
    {
        [Header("Arrow Visual")]
        [Tooltip("Optional custom 3D arrow prefab pointing along local +Z. If null, a procedural 3D arrow is created.")]
        [SerializeField] private GameObject arrowPrefab;
        [SerializeField] private Color arrowColor = new Color(1.00f, 0.30f, 0.28f, 1f);
        [SerializeField, Min(0.05f)] private float arrowLength = 0.36f;
        [SerializeField, Min(0.01f)] private float arrowRadius = 0.025f;
        [Tooltip("Serialized URP Unlit shader reference to prevent shader stripping in mobile APK/IPA builds.")]
        [SerializeField] private Shader unlitShader;

        [Header("Motion & Smoothing")]
        [SerializeField, Min(0f)] private float pulseAmplitude = 0.045f;
        [SerializeField, Min(0f)] private float pulseFrequency = 4.5f;
        [SerializeField, Min(0f)] private float positionSmoothSpeed = 14f;
        [SerializeField, Min(0f)] private float rotationSmoothSpeed = 14f;

        [Header("Severity Filter")]
        [Tooltip("Show the 3D corrective arrow only when posture match drops to or below this threshold (%).")]
        [SerializeField, Range(0f, 100f)] private float maxMatchPercentToShowArrow = 72f;
        [Tooltip("Require the severe error to persist for at least this duration (seconds) before showing the arrow.")]
        [SerializeField, Min(0f)] private float minErrorDurationSeconds = 0.25f;

        [Header("Optional Integrations (UI & Mock)")]
        [SerializeField] private WorkoutUIManager uiManager;
        [SerializeField] private MockFeedbackProvider mockProvider;

        private GameObject _arrowInstance;
        private Material _arrowMaterial;
        private Mesh _coneMesh;

        private bool _isActive;
        private float _severeErrorTimer;
        private float _lastFeedbackTime = -1f;
        private Vector3 _targetPosition;
        private Quaternion _targetRotation = Quaternion.identity;
        private Vector3 _targetDirection = Vector3.forward;

        private void Awake()
        {
            BuildArrowVisual();
            HideArrow();
        }

        private void OnEnable()
        {
            if (mockProvider != null)
                mockProvider.OnFeedbackGenerated += ApplyFeedback;

            if (uiManager != null)
            {
                uiManager.OnRestStarted += HideArrow;
                uiManager.OnWorkoutEnded += HideArrow;
            }
        }

        private void OnDisable()
        {
            if (mockProvider != null)
                mockProvider.OnFeedbackGenerated -= ApplyFeedback;

            if (uiManager != null)
            {
                uiManager.OnRestStarted -= HideArrow;
                uiManager.OnWorkoutEnded -= HideArrow;
            }
        }

        private void Update()
        {
            if (!_isActive || _arrowInstance == null)
                return;

            float dt = Time.deltaTime;
            float pulse = Mathf.Sin(Time.time * pulseFrequency) * pulseAmplitude;
            Vector3 desiredPos = _targetPosition + _targetDirection * pulse;

            if (positionSmoothSpeed > 0f)
            {
                float tp = 1f - Mathf.Exp(-positionSmoothSpeed * dt);
                _arrowInstance.transform.position = Vector3.Lerp(_arrowInstance.transform.position, desiredPos, tp);
            }
            else
            {
                _arrowInstance.transform.position = desiredPos;
            }

            if (rotationSmoothSpeed > 0f)
            {
                float tr = 1f - Mathf.Exp(-rotationSmoothSpeed * dt);
                _arrowInstance.transform.rotation = Quaternion.Slerp(_arrowInstance.transform.rotation, _targetRotation, tr);
            }
            else
            {
                _arrowInstance.transform.rotation = _targetRotation;
            }
        }

        private void OnDestroy()
        {
            if (_arrowMaterial != null) Destroy(_arrowMaterial);
            if (_coneMesh != null) Destroy(_coneMesh);
        }

        #region Public API

        /// <summary>
        /// Activates, positions, and orients the 3D corrective arrow from ExerciseFeedback.
        /// </summary>
        public void ApplyFeedback(ExerciseFeedback feedback)
        {
            float now = Time.time;
            float feedbackDt = (_lastFeedbackTime >= 0f && (now - _lastFeedbackTime) > 0f && (now - _lastFeedbackTime) <= 0.5f)
                ? (now - _lastFeedbackTime)
                : Time.deltaTime;
            _lastFeedbackTime = now;

            bool isSevereError = feedback.hasError
                              && feedback.correctionDir.sqrMagnitude >= 0.0001f
                              && feedback.matchPercent <= maxMatchPercentToShowArrow;

            if (!isSevereError)
            {
                _severeErrorTimer = 0f;
                if (_isActive)
                    HideArrow();
                return;
            }

            _severeErrorTimer += feedbackDt;
            if (_severeErrorTimer < minErrorDurationSeconds)
                return;

            Vector3 dir = feedback.correctionDir.normalized;

            // Attenuate camera-axis depth component so the arrow always points legibly in the screen plane (never just a head-on dot)
            Camera cam = Camera.main;
            if (cam != null)
            {
                Vector3 camFwd = cam.transform.forward;
                float depthComponent = Vector3.Dot(dir, camFwd);
                Vector3 screenPlaneDir = dir - camFwd * depthComponent;
                Vector3 flattened = screenPlaneDir + camFwd * (depthComponent * 0.22f);
                if (flattened.sqrMagnitude > 0.0001f)
                    dir = flattened.normalized;
            }

            _targetDirection = dir;
            // Offset slightly toward the main camera so the arrow stays clearly visible in front of both the green avatar and skeleton
            Vector3 cameraPull = cam != null ? -cam.transform.forward * 0.14f : Vector3.zero;
            _targetPosition = feedback.errorWorldPos + cameraPull;

            // Safe up vector when pointing nearly straight up/down (prevents LookRotation gimbal snap)
            Vector3 safeUp = Mathf.Abs(Vector3.Dot(dir, Vector3.up)) > 0.95f ? Vector3.right : Vector3.up;
            _targetRotation = Quaternion.LookRotation(dir, safeUp);

            if (!_isActive && _arrowInstance != null)
            {
                _arrowInstance.transform.position = _targetPosition;
                _arrowInstance.transform.rotation = _targetRotation;
                _arrowInstance.SetActive(true);
            }

            _isActive = true;
        }

        public void HideArrow()
        {
            _isActive = false;
            _severeErrorTimer = 0f;
            _lastFeedbackTime = -1f;
            if (_arrowInstance != null && _arrowInstance.activeSelf)
                _arrowInstance.SetActive(false);
        }

        #endregion

        #region Procedural 3D Arrow Construction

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

        private void BuildArrowVisual()
        {
            if (arrowPrefab != null)
            {
                _arrowInstance = Instantiate(arrowPrefab, transform);
                _arrowInstance.name = "CorrectionArrow_Instance";
                return;
            }

            Shader resolvedShader = unlitShader != null ? unlitShader : Shader.Find("Universal Render Pipeline/Unlit");
            if (resolvedShader == null)
                resolvedShader = Shader.Find("Unlit/Color");
            if (resolvedShader == null)
                resolvedShader = Shader.Find("Sprites/Default");
            if (resolvedShader == null)
            {
                Debug.LogError("[CorrectionArrowController] Nessuno shader Unlit disponibile per la freccia 3D.");
                return;
            }

            _arrowMaterial = new Material(resolvedShader)
            {
                color = arrowColor,
                renderQueue = 3100
            };
            if (_arrowMaterial.HasProperty("_BaseColor"))
                _arrowMaterial.SetColor("_BaseColor", arrowColor);
            if (_arrowMaterial.HasProperty("_Color"))
                _arrowMaterial.SetColor("_Color", arrowColor);

            _arrowInstance = new GameObject("CorrectionArrow_Procedural");
            _arrowInstance.transform.SetParent(transform, false);

            float shaftLength = arrowLength * 0.65f;
            float headLength = arrowLength * 0.35f;

            // Shaft (Cylinder rotated to align along +Z)
            GameObject shaft = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            shaft.name = "Shaft";
            shaft.transform.SetParent(_arrowInstance.transform, false);
            Collider shaftCol = shaft.GetComponent<Collider>();
            if (shaftCol != null) Destroy(shaftCol);

            shaft.transform.localPosition = new Vector3(0f, 0f, shaftLength * 0.5f);
            shaft.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            shaft.transform.localScale = new Vector3(arrowRadius * 2f, shaftLength * 0.5f, arrowRadius * 2f);

            Renderer shaftRend = shaft.GetComponent<Renderer>();
            if (shaftRend != null)
            {
                shaftRend.sharedMaterial = _arrowMaterial;
                shaftRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            // Head (Procedural Cone pointing along +Z)
            GameObject head = new GameObject("Head", typeof(MeshFilter), typeof(MeshRenderer));
            head.transform.SetParent(_arrowInstance.transform, false);
            head.transform.localPosition = new Vector3(0f, 0f, shaftLength);

            _coneMesh = CreateConeMesh(arrowRadius * 2.4f, headLength, 16);
            head.GetComponent<MeshFilter>().sharedMesh = _coneMesh;

            MeshRenderer headRend = head.GetComponent<MeshRenderer>();
            headRend.sharedMaterial = _arrowMaterial;
            headRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static Mesh CreateConeMesh(float radius, float height, int segments)
        {
            Mesh mesh = new Mesh { name = "ArrowConeMesh" };

            int vertCount = segments + 2; // ring + tip + base center
            Vector3[] vertices = new Vector3[vertCount];
            int[] triangles = new int[segments * 6];

            int tipIndex = segments;
            int baseCenterIndex = segments + 1;

            for (int i = 0; i < segments; i++)
            {
                float angle = (i / (float)segments) * Mathf.PI * 2f;
                vertices[i] = new Vector3(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius, 0f);
            }

            vertices[tipIndex] = new Vector3(0f, 0f, height);
            vertices[baseCenterIndex] = Vector3.zero;

            int t = 0;
            for (int i = 0; i < segments; i++)
            {
                int next = (i + 1) % segments;

                // Side triangle (clockwise winding facing outward toward +Z tip)
                triangles[t++] = i;
                triangles[t++] = tipIndex;
                triangles[t++] = next;

                // Base cap triangle (facing -Z)
                triangles[t++] = baseCenterIndex;
                triangles[t++] = i;
                triangles[t++] = next;
            }

            mesh.vertices = vertices;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        #endregion
    }
}
