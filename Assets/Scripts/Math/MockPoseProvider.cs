using System;
using UnityEngine;
using RehabTrainer.Core;

namespace RehabTrainer.Math
{
    /// <summary>
    /// Simulates the AI Pose Estimation module (Modules 1-2) during standalone testing of Module 3.
    /// Reads bones from a Humanoid Animator (e.g. Y Bot playing Air Squat) and optionally injects
    /// posture errors and 3D spatial jitter via Inspector sliders.
    /// </summary>
    public class MockPoseProvider : MonoBehaviour
    {
        [Header("Source Avatar")]
        [Tooltip("Humanoid Animator to sample. If empty, uses the Animator on this GameObject.")]
        [SerializeField] private Animator targetAnimator;

        [Header("Simulated Posture Errors (Inspector Test)")]
        [Tooltip("Shifts both knees forward/backward along the avatar's forward axis (meters).")]
        [Range(-0.4f, 0.4f)]
        public float simulatedKneeOffsetZ = 0f;

        [Tooltip("Adds vertical offset to the hips (meters) to simulate shallower/deeper squats.")]
        [Range(-0.3f, 0.3f)]
        public float simulatedHipOffsetY = 0f;

        [Tooltip("Adds random 3D noise to all visible joints (millimeters) to test jitter tracking.")]
        [Range(0f, 30f)]
        public float simulatedNoiseMm = 0f;

        [Tooltip("Simulates tracking loss (isDetected = false).")]
        public bool simulateDetectionLoss = false;

        [Header("Debug Gizmos (Scene View)")]
        [SerializeField] private bool drawGizmos = true;
        [SerializeField] private Color jointColor = Color.cyan;
        [SerializeField] private Color boneColor = Color.green;
        [SerializeField] private float jointRadius = 0.025f;

        /// <summary>
        /// Fired every frame in LateUpdate with the latest simulated PoseFrame.
        /// Mirrors the event signature expected from the real AI module.
        /// </summary>
        public event Action<PoseFrame> OnPoseUpdated;

        private PoseFrame currentFrame;

        public PoseFrame CurrentFrame => currentFrame;

        /// <summary>
        /// Dynamically assigns the Humanoid Animator sampled by this mock provider
        /// (e.g. when GhostController switches between Y Bot male and X Bot female).
        /// </summary>
        public void SetTargetAnimator(Animator animator)
        {
            targetAnimator = animator;
        }

        private void Awake()
        {
            if (targetAnimator == null)
            {
                targetAnimator = GetComponent<Animator>();
            }

            currentFrame = PoseFrame.CreateEmpty();
        }

        private void LateUpdate()
        {
            if (simulateDetectionLoss)
            {
                currentFrame.isDetected = false;
                currentFrame.timestamp = Time.time;
                OnPoseUpdated?.Invoke(currentFrame);
                return;
            }

            if (!AnimatorPoseExtractor.Extract(targetAnimator, ref currentFrame))
            {
                OnPoseUpdated?.Invoke(currentFrame);
                return;
            }

            ApplySimulatedPerturbations();
            OnPoseUpdated?.Invoke(currentFrame);
        }

        private void ApplySimulatedPerturbations()
        {
            // 1. Simulated knee forward/backward error
            if (Mathf.Abs(simulatedKneeOffsetZ) > 0.0001f)
            {
                Vector3 forward = targetAnimator != null ? targetAnimator.transform.forward : Vector3.forward;
                Vector3 kneeDelta = forward * simulatedKneeOffsetZ;
                OffsetLandmark(PoseLandmark.LeftKnee, kneeDelta);
                OffsetLandmark(PoseLandmark.RightKnee, kneeDelta);
            }

            // 2. Simulated hip height error
            if (Mathf.Abs(simulatedHipOffsetY) > 0.0001f)
            {
                Vector3 hipDelta = Vector3.up * simulatedHipOffsetY;
                OffsetLandmark(PoseLandmark.LeftHip, hipDelta);
                OffsetLandmark(PoseLandmark.RightHip, hipDelta);
            }

            // 3. Simulated 3D sensor / AI jitter (mm -> meters)
            if (simulatedNoiseMm > 0.001f)
            {
                float noiseMeters = simulatedNoiseMm * 0.001f;
                for (int i = 0; i < PoseFrame.LandmarkCount; i++)
                {
                    if (currentFrame.visibility[i] > 0.5f)
                    {
                        currentFrame.landmarks[i] += UnityEngine.Random.insideUnitSphere * noiseMeters;
                    }
                }
            }
        }

        private void OffsetLandmark(PoseLandmark landmark, Vector3 delta)
        {
            int idx = (int)landmark;
            if (currentFrame.visibility[idx] > 0.5f)
            {
                currentFrame.landmarks[idx] += delta;
            }
        }

        private void OnDrawGizmos()
        {
            if (!drawGizmos || !currentFrame.IsValid)
                return;

            // Draw joints
            Gizmos.color = jointColor;
            for (int i = 0; i < PoseFrame.LandmarkCount; i++)
            {
                if (currentFrame.visibility[i] > 0.5f)
                {
                    Gizmos.DrawSphere(currentFrame.landmarks[i], jointRadius);
                }
            }

            // Draw skeleton bones
            Gizmos.color = boneColor;
            foreach (var (a, b) in AnimatorPoseExtractor.MainConnections)
            {
                int idxA = (int)a;
                int idxB = (int)b;
                if (currentFrame.visibility[idxA] > 0.5f && currentFrame.visibility[idxB] > 0.5f)
                {
                    Gizmos.DrawLine(currentFrame.landmarks[idxA], currentFrame.landmarks[idxB]);
                }
            }
        }
    }
}
