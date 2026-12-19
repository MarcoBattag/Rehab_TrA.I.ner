using RehabTrainer.Core;
using UnityEngine;

namespace RehabTrainer.AI
{
    /// <summary>
    /// Adaptive 1€ (One-Euro) low-pass filter (Casiez et al., CHI 2012) for 33 BlazePose 3D &amp; 2D keypoints.
    /// Strongly suppresses high-frequency jitter when the user holds a static posture (Plank / Squat bottom),
    /// while dynamically raising the cutoff frequency during fast movements (Kettlebell Swing / Snatch) to avoid lag.
    /// </summary>
    public sealed class OneEuroPoseFilter
    {
        private struct ScalarFilter
        {
            public bool initialized;
            public float prevValue;
            public float prevDerivative;

            public void Reset()
            {
                initialized = false;
                prevValue = 0f;
                prevDerivative = 0f;
            }

            public float Filter(float value, float dt, float minCutoff, float beta, float dCutoff)
            {
                if (!initialized || dt <= 1e-5f)
                {
                    initialized = true;
                    prevValue = value;
                    prevDerivative = 0f;
                    return value;
                }

                // Estimate & smooth signal derivative (velocity)
                float rawDeriv = (value - prevValue) / dt;
                float alphaD = ComputeAlpha(dCutoff, dt);
                float smoothDeriv = Mathf.Lerp(prevDerivative, rawDeriv, alphaD);

                // Adaptive cutoff increases with movement speed
                float cutoff = minCutoff + beta * Mathf.Abs(smoothDeriv);
                float alpha = ComputeAlpha(cutoff, dt);
                float filtered = Mathf.Lerp(prevValue, value, alpha);

                prevValue = filtered;
                prevDerivative = smoothDeriv;
                return filtered;
            }

            private static float ComputeAlpha(float cutoffHz, float dt)
            {
                float tau = 1f / (2f * Mathf.PI * Mathf.Max(0.001f, cutoffHz));
                return 1f / (1f + tau / dt);
            }
        }

        private readonly ScalarFilter[] _filters3DX = new ScalarFilter[PoseFrame.LandmarkCount];
        private readonly ScalarFilter[] _filters3DY = new ScalarFilter[PoseFrame.LandmarkCount];
        private readonly ScalarFilter[] _filters3DZ = new ScalarFilter[PoseFrame.LandmarkCount];

        private readonly ScalarFilter[] _filters2DX = new ScalarFilter[PoseFrame.LandmarkCount];
        private readonly ScalarFilter[] _filters2DY = new ScalarFilter[PoseFrame.LandmarkCount];

        private float _lastTimestamp = -1f;

        /// <summary>Minimum cutoff frequency in Hz when stationary (lower = less jitter when still).</summary>
        public float MinCutoff { get; set; } = 1.2f;

        /// <summary>Speed coefficient (higher = less lag during fast motion).</summary>
        public float Beta { get; set; } = 0.06f;

        /// <summary>Cutoff frequency in Hz for derivative smoothing.</summary>
        public float DerivativeCutoff { get; set; } = 1.0f;

        public OneEuroPoseFilter(float minCutoff = 1.2f, float beta = 0.06f, float derivativeCutoff = 1.0f)
        {
            MinCutoff = minCutoff;
            Beta = beta;
            DerivativeCutoff = derivativeCutoff;
        }

        public void Reset()
        {
            _lastTimestamp = -1f;
            for (int i = 0; i < PoseFrame.LandmarkCount; i++)
            {
                _filters3DX[i].Reset();
                _filters3DY[i].Reset();
                _filters3DZ[i].Reset();
                _filters2DX[i].Reset();
                _filters2DY[i].Reset();
            }
        }

        /// <summary>
        /// Filters 33 3D keypoints (and optionally 33 2D image keypoints) at the given timestamp (seconds).
        /// </summary>
        public void FilterLandmarks(
            Vector3[] raw3D,
            Vector3[] outFiltered3D,
            float[] visibility,
            float timestamp,
            Vector2[] raw2D = null,
            Vector2[] outFiltered2D = null,
            float minTrackVisibility = 0.15f)
        {
            float dt = (_lastTimestamp >= 0f) ? (timestamp - _lastTimestamp) : (1f / 30f);
            _lastTimestamp = timestamp;

            // If tracking paused for > 0.35s, reset histories so landmarks snap immediately to the new pose
            if (dt > 0.35f || dt <= 0f)
            {
                Reset();
                _lastTimestamp = timestamp;
                dt = 1f / 30f;
            }

            for (int i = 0; i < PoseFrame.LandmarkCount; i++)
            {
                Vector3 p = raw3D[i];
                if (visibility != null && visibility[i] < minTrackVisibility)
                {
                    // Re-seed occluded landmarks so they don't drift when they become visible again
                    _filters3DX[i].Reset();
                    _filters3DY[i].Reset();
                    _filters3DZ[i].Reset();
                    outFiltered3D[i] = p;
                }
                else
                {
                    outFiltered3D[i] = new Vector3(
                        _filters3DX[i].Filter(p.x, dt, MinCutoff, Beta, DerivativeCutoff),
                        _filters3DY[i].Filter(p.y, dt, MinCutoff, Beta, DerivativeCutoff),
                        _filters3DZ[i].Filter(p.z, dt, MinCutoff, Beta, DerivativeCutoff));
                }

                if (raw2D != null && outFiltered2D != null)
                {
                    Vector2 p2 = raw2D[i];
                    if (visibility != null && visibility[i] < minTrackVisibility)
                    {
                        _filters2DX[i].Reset();
                        _filters2DY[i].Reset();
                        outFiltered2D[i] = p2;
                    }
                    else
                    {
                        outFiltered2D[i] = new Vector2(
                            _filters2DX[i].Filter(p2.x, dt, MinCutoff * 1.5f, Beta * 1.2f, DerivativeCutoff),
                            _filters2DY[i].Filter(p2.y, dt, MinCutoff * 1.5f, Beta * 1.2f, DerivativeCutoff));
                    }
                }
            }
        }
    }
}
