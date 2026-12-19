using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace RehabTrainer.AR_UI
{
    /// <summary>
    /// Anchors and positions the 3D Ghost Avatar on a detected AR plane using ARRaycastManager.
    /// On screen tap (ignoring UI touches), raycasts against AR planes, moves the avatar to hitPose.position,
    /// and rotates it upright to face the AR camera.
    /// Includes an Editor virtual-floor fallback so placement can be tested without a physical device.
    /// </summary>
    public class ARAvatarAnchor : MonoBehaviour
    {
        [Header("AR Foundation References")]
        [Tooltip("ARRaycastManager on XR Origin. Auto-found if left empty.")]
        [SerializeField] private ARRaycastManager raycastManager;
        [Tooltip("AR Camera (or Main Camera in Editor). Auto-found via Camera.main if left empty.")]
        [SerializeField] private Camera arCamera;

        [Header("Target Avatar")]
        [Tooltip("Root Transform of the GhostAvatar to reposition.")]
        [SerializeField] private Transform avatarTransform;

        [Header("Behavior")]
        [Tooltip("When true, locks placement after a successful tap until ResetAnchor() is called.")]
        [SerializeField] private bool lockAfterPlacement = true;
        [Tooltip("Allow clicking a virtual horizontal plane when testing in the Unity Editor without AR planes.")]
        [SerializeField] private bool allowEditorVirtualFloorFallback = true;
        [SerializeField] private float editorVirtualFloorY = 0f;

        [Header("Optional UI Integration")]
        [SerializeField] private WorkoutUIManager uiManager;

        /// <summary>Raised whenever the avatar is placed/repositioned at a new world Pose.</summary>
        public event Action<Pose> OnAvatarAnchored;

        /// <summary>True once the avatar has been anchored and placement is locked.</summary>
        public bool IsAnchored { get; private set; }

        private static readonly List<ARRaycastHit> RaycastHits = new List<ARRaycastHit>();

        private void Awake()
        {
            if (raycastManager == null)
                raycastManager = FindFirstObjectByType<ARRaycastManager>();

            if (arCamera == null)
                arCamera = Camera.main;
        }

        private void OnEnable()
        {
            if (uiManager != null)
                uiManager.OnRepositionAvatarRequested += ResetAnchor;
        }

        private void OnDisable()
        {
            if (uiManager != null)
                uiManager.OnRepositionAvatarRequested -= ResetAnchor;
        }

        private void Update()
        {
            if (avatarTransform == null)
                return;

            if (lockAfterPlacement && IsAnchored)
                return;

            // Only allow tapping to place while on the Workout screen (if UIManager is linked)
            if (uiManager != null && uiManager.CurrentState != WorkoutUIManager.UIState.Workout)
                return;

            if (!TryGetTapScreenPosition(out Vector2 screenPos, out int pointerId))
                return;

            if (IsPointerOverUI(pointerId))
                return;

            TryPlaceAtScreenPosition(screenPos);
        }

        /// <summary>
        /// Unlocks the anchor so the next tap on a detected AR plane repositions the Ghost Avatar.
        /// Connect this to the UI "Riposiziona Avatar" button.
        /// </summary>
        public void ResetAnchor()
        {
            IsAnchored = false;
            Debug.Log("[ARAvatarAnchor] Ancoraggio resettato: tocca un piano per riposizionare l'avatar.");
        }

        /// <summary>
        /// Convenience method to place the avatar directly in front of the camera at a given distance.
        /// </summary>
        public void PlaceInFrontOfCamera(float distanceMeters = 2.5f)
        {
            if (avatarTransform == null)
                return;

            Camera cam = arCamera != null ? arCamera : Camera.main;
            if (cam == null)
                return;

            Vector3 flatForward = cam.transform.forward;
            flatForward.y = 0f;
            if (flatForward.sqrMagnitude < 0.0001f)
                flatForward = Vector3.forward;
            flatForward.Normalize();

            Vector3 pos = cam.transform.position + flatForward * distanceMeters;
            pos.y = editorVirtualFloorY;

            ApplyPlacement(pos);
        }

        private void TryPlaceAtScreenPosition(Vector2 screenPos)
        {
            // 1. AR Foundation plane raycast (device / XR Simulation)
            if (raycastManager != null)
            {
                RaycastHits.Clear();
                if (raycastManager.Raycast(screenPos, RaycastHits, TrackableType.PlaneWithinPolygon))
                {
                    Pose hitPose = RaycastHits[0].pose;
                    ApplyPlacement(hitPose.position);
                    return;
                }
            }

            // 2. Editor fallback: intersect a virtual horizontal floor plane for desktop testing
            if (allowEditorVirtualFloorFallback)
            {
                Camera cam = arCamera != null ? arCamera : Camera.main;
                if (cam == null)
                    return;

                Ray ray = cam.ScreenPointToRay(screenPos);
                Plane floor = new Plane(Vector3.up, new Vector3(0f, editorVirtualFloorY, 0f));
                if (floor.Raycast(ray, out float enter) && enter > 0.3f && enter < 15f)
                {
                    ApplyPlacement(ray.GetPoint(enter));
                }
            }
        }

        private void ApplyPlacement(Vector3 worldPosition)
        {
            avatarTransform.position = worldPosition;

            Camera cam = arCamera != null ? arCamera : Camera.main;
            Quaternion targetRot = avatarTransform.rotation;
            if (cam != null)
            {
                Vector3 toCamera = cam.transform.position - worldPosition;
                toCamera.y = 0f;
                if (toCamera.sqrMagnitude > 0.0001f)
                {
                    targetRot = Quaternion.LookRotation(toCamera.normalized, Vector3.up);
                    avatarTransform.rotation = targetRot;
                }
            }

            IsAnchored = true;
            OnAvatarAnchored?.Invoke(new Pose(worldPosition, targetRot));
            Debug.Log($"[ARAvatarAnchor] Avatar posizionato a {worldPosition:F2}");
        }

        private static bool TryGetTapScreenPosition(out Vector2 screenPos, out int pointerId)
        {
            screenPos = Vector2.zero;
            pointerId = -1;

#if ENABLE_INPUT_SYSTEM
            Touchscreen ts = Touchscreen.current;
            if (ts != null && ts.primaryTouch.press.wasPressedThisFrame)
            {
                screenPos = ts.primaryTouch.position.ReadValue();
                pointerId = ts.primaryTouch.touchId.ReadValue();
                return true;
            }

            Mouse mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                screenPos = mouse.position.ReadValue();
                pointerId = -1;
                return true;
            }

            return false;
#else
            if (Input.touchCount > 0)
            {
                Touch t = Input.GetTouch(0);
                if (t.phase == TouchPhase.Began)
                {
                    screenPos = t.position;
                    pointerId = t.fingerId;
                    return true;
                }
                return false;
            }

            if (Input.GetMouseButtonDown(0))
            {
                screenPos = Input.mousePosition;
                pointerId = -1;
                return true;
            }

            return false;
#endif
        }

        private static bool IsPointerOverUI(int pointerId)
        {
            EventSystem es = EventSystem.current;
            if (es == null)
                return false;

            return pointerId >= 0
                ? es.IsPointerOverGameObject(pointerId)
                : es.IsPointerOverGameObject();
        }
    }
}
