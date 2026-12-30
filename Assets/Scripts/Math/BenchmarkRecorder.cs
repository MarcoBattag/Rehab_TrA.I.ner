using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using RehabTrainer.Core;
using RehabTrainer.AI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace RehabTrainer.Math
{
    /// <summary>
    /// Quantitative benchmark logger for "Show It with Numbers" evaluation.
    /// Captures per-frame AI latency (ms), FPS, GPU/CPU backend, ROI tracking, One-Euro smoothing,
    /// spatial jitter (mm), ghost deviation (mm), angular error (°), posture match (%), and rep count.
    ///
    /// Exports a CSV file to &lt;ProjectRoot&gt;/Benchmarks/ and prints a Mean / Min / Max / StdDev summary
    /// directly in the Unity Console.
    /// </summary>
    public class BenchmarkRecorder : MonoBehaviour
    {
        [Header("References (Auto-Found If Empty)")]
        [SerializeField] private PosePipelineController aiPipeline;
        [SerializeField] private ExerciseEvaluator evaluator;
        [SerializeField] private MockPoseProvider mockPoseProvider;

        [Header("Recording Settings")]
        [Tooltip("Short tag added to the CSV filename and summary (e.g. GPU_ROI_ON, CPU_ROI_OFF, Static_Raw, Static_OneEuro).")]
        [SerializeField] private string testLabel = "GPU_ROI_ON";
        [Tooltip("Automatic recording duration in seconds (0 = stop manually with F9 or button).")]
        [SerializeField, Min(0f)] private float autoStopSeconds = 10f;
        [Tooltip("Show a small clickable Start/Stop button in Game/Simulator view.")]
        [SerializeField] private bool showControlButton = true;
        [Tooltip("Keep the benchmark button hidden on standalone mobile builds unless explicitly enabled.")]
        [SerializeField] private bool hideButtonOnDevice = true;

        [Header("Live Status (Read-Only)")]
        [SerializeField] private bool isRecording;
        [SerializeField] private float elapsedSeconds;
        [SerializeField] private int recordedSamples;
        [SerializeField] private string lastSavedCsvPath;

        private readonly List<Sample> _samples = new List<Sample>(1024);
        private float _smoothedFps = 60f;
        private GUIStyle _buttonStyle;

        private struct Sample
        {
            public float timeSec;
            public string backend;
            public bool roiTracking;
            public bool smoothing;
            public float fps;
            public float inferenceMs;
            public float aiJitterMm;
            public float mathJitterMm;
            public float matchPercent;
            public float deviationMm;
            public float angleErrorDeg;
            public float primaryAngleDeg;
            public int repCount;
            public bool hasError;
            public string fsmState;
            public float mockKneeOffsetZ;
            public float mockNoiseMm;
        }

        private void Awake()
        {
            if (aiPipeline == null) aiPipeline = FindFirstObjectByType<PosePipelineController>();
            if (evaluator == null) evaluator = FindFirstObjectByType<ExerciseEvaluator>();
            if (mockPoseProvider == null) mockPoseProvider = FindFirstObjectByType<MockPoseProvider>();
        }

        private void Update()
        {
            if (Time.unscaledDeltaTime > 0.0001f)
            {
                float instantFps = 1f / Time.unscaledDeltaTime;
                _smoothedFps = Mathf.Lerp(_smoothedFps, instantFps, 0.1f);
            }

            if (WasF9PressedThisFrame())
            {
                ToggleRecording();
            }

            if (!isRecording)
                return;

            elapsedSeconds += Time.unscaledDeltaTime;
            CaptureSample();

            if (autoStopSeconds > 0f && elapsedSeconds >= autoStopSeconds)
            {
                StopAndExport();
            }
        }

        [ContextMenu("Start / Stop Benchmark Recording")]
        public void ToggleRecording()
        {
            if (isRecording)
                StopAndExport();
            else
                StartRecording();
        }

        public void StartRecording()
        {
            if (aiPipeline == null) aiPipeline = FindFirstObjectByType<PosePipelineController>();
            if (evaluator == null) evaluator = FindFirstObjectByType<ExerciseEvaluator>();
            if (mockPoseProvider == null) mockPoseProvider = FindFirstObjectByType<MockPoseProvider>();

            _samples.Clear();
            elapsedSeconds = 0f;
            recordedSamples = 0;
            isRecording = true;

            Debug.Log($"[BenchmarkRecorder] Registrazione AVVIATA ('{testLabel}', durata: {(autoStopSeconds > 0f ? autoStopSeconds + "s" : "manuale")}).");
        }

        public void StopAndExport()
        {
            if (!isRecording)
                return;

            isRecording = false;
            if (_samples.Count == 0)
            {
                Debug.LogWarning("[BenchmarkRecorder] Nessun frame registrato.");
                return;
            }

            string csvPath = WriteCsv();
            lastSavedCsvPath = csvPath;
            LogSummary(csvPath);
        }

        private void CaptureSample()
        {
            bool hasLiveAI = aiPipeline != null && aiPipeline.isActiveAndEnabled;
            bool hasEval = evaluator != null;
            bool hasMock = mockPoseProvider != null && mockPoseProvider.isActiveAndEnabled;

            ExerciseFeedback fb = hasEval ? evaluator.CurrentFeedback : ExerciseFeedback.Default();

            var s = new Sample
            {
                timeSec = elapsedSeconds,
                backend = hasLiveAI ? (aiPipeline.ActiveBackendIsGpu ? "GPU" : "CPU") : "MOCK",
                roiTracking = hasLiveAI && aiPipeline.UseRoiTracking,
                smoothing = hasLiveAI && aiPipeline.EnableSmoothing,
                fps = hasLiveAI ? aiPipeline.SmoothedFps : _smoothedFps,
                inferenceMs = hasLiveAI ? aiPipeline.SmoothedInferenceMs : 0f,
                aiJitterMm = hasLiveAI ? aiPipeline.SpatialJitterMm : 0f,
                mathJitterMm = fb.spatialJitterMm,
                matchPercent = fb.matchPercent,
                deviationMm = fb.meanDeviationMm,
                angleErrorDeg = fb.meanAngleErrorDeg,
                primaryAngleDeg = hasEval ? evaluator.PrimaryJointAngleDeg : 0f,
                repCount = fb.repCount,
                hasError = fb.hasError,
                fsmState = hasEval ? evaluator.CurrentFsmState.ToString() : "None",
                mockKneeOffsetZ = hasMock ? mockPoseProvider.simulatedKneeOffsetZ : 0f,
                mockNoiseMm = hasMock ? mockPoseProvider.simulatedNoiseMm : 0f
            };

            _samples.Add(s);
            recordedSamples = _samples.Count;
        }

        private string WriteCsv()
        {
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName ?? Application.persistentDataPath;
            string dir = Path.Combine(projectRoot, "Benchmarks");
            Directory.CreateDirectory(dir);

            string safeLabel = SanitizeFileName(string.IsNullOrWhiteSpace(testLabel) ? "Run" : testLabel);
            string fileName = $"benchmark_{safeLabel}_{DateTime.Now:yyyyMMdd_HHmmss}.csv";
            string fullPath = Path.Combine(dir, fileName);

            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder(_samples.Count * 96);
            sb.AppendLine("time_s,backend,roi_tracking,smoothing,fps,inference_ms,ai_jitter_mm,math_jitter_mm,match_percent,deviation_mm,angle_error_deg,primary_angle_deg,rep_count,has_error,fsm_state,mock_knee_offset_m,mock_noise_mm");

            for (int i = 0; i < _samples.Count; i++)
            {
                Sample s = _samples[i];
                sb.Append(s.timeSec.ToString("F3", inv)).Append(',')
                  .Append(s.backend).Append(',')
                  .Append(s.roiTracking ? "1" : "0").Append(',')
                  .Append(s.smoothing ? "1" : "0").Append(',')
                  .Append(s.fps.ToString("F2", inv)).Append(',')
                  .Append(s.inferenceMs.ToString("F2", inv)).Append(',')
                  .Append(s.aiJitterMm.ToString("F2", inv)).Append(',')
                  .Append(s.mathJitterMm.ToString("F2", inv)).Append(',')
                  .Append(s.matchPercent.ToString("F2", inv)).Append(',')
                  .Append(s.deviationMm.ToString("F2", inv)).Append(',')
                  .Append(s.angleErrorDeg.ToString("F2", inv)).Append(',')
                  .Append(s.primaryAngleDeg.ToString("F2", inv)).Append(',')
                  .Append(s.repCount).Append(',')
                  .Append(s.hasError ? "1" : "0").Append(',')
                  .Append(s.fsmState).Append(',')
                  .Append(s.mockKneeOffsetZ.ToString("F3", inv)).Append(',')
                  .Append(s.mockNoiseMm.ToString("F1", inv))
                  .AppendLine();
            }

            File.WriteAllText(fullPath, sb.ToString(), Encoding.UTF8);
            return fullPath;
        }

        private void LogSummary(string csvPath)
        {
            int n = _samples.Count;
            Sample last = _samples[n - 1];

            ComputeStats(s => s.fps, out float fpsAvg, out float fpsMin, out float fpsMax, out _);
            ComputeStats(s => s.inferenceMs, out float msAvg, out float msMin, out float msMax, out float msStd);
            ComputeStats(s => s.aiJitterMm, out float aiJitAvg, out _, out float aiJitMax, out _);
            ComputeStats(s => s.mathJitterMm, out float mathJitAvg, out _, out float mathJitMax, out _);
            ComputeStats(s => s.matchPercent, out float matchAvg, out float matchMin, out float matchMax, out _);
            ComputeStats(s => s.deviationMm, out float devAvg, out _, out float devMax, out _);
            ComputeStats(s => s.angleErrorDeg, out float angAvg, out _, out float angMax, out _);

            int errorFrames = 0;
            for (int i = 0; i < n; i++)
                if (_samples[i].hasError) errorFrames++;

            float errorPct = (errorFrames * 100f) / n;

            string summary =
                $"========== BENCHMARK SUMMARY: {testLabel} ==========\n" +
                $"Mode: {last.backend} | ROI Tracking: {last.roiTracking} | Smoothing: {last.smoothing}\n" +
                $"Durata: {elapsedSeconds:F2}s | Campioni: {n}\n" +
                $"FPS:              Media {fpsAvg:F1} (Min {fpsMin:F1} / Max {fpsMax:F1})\n" +
                $"Inferenza AI:     Media {msAvg:F2} ms ± {msStd:F2} ms (Min {msMin:F2} / Max {msMax:F2})\n" +
                $"Jitter AI (1f):   Media {aiJitAvg:F2} mm (Max {aiJitMax:F2} mm)\n" +
                $"Jitter Math (30f):Media {mathJitAvg:F2} mm (Max {mathJitMax:F2} mm)\n" +
                $"Posture Match:    Media {matchAvg:F1}% (Min {matchMin:F1}% / Max {matchMax:F1}%)\n" +
                $"Deviazione Ghost: Media {devAvg:F1} mm (Max {devMax:F1} mm)\n" +
                $"Errore Angolare:  Media {angAvg:F1}° (Max {angMax:F1}°)\n" +
                $"Reps Valide:      {last.repCount} | Frame con Errore: {errorPct:F1}%\n" +
                $"CSV salvato in:   {csvPath}\n" +
                $"====================================================";

            Debug.Log(summary);
        }

        private void ComputeStats(Func<Sample, float> selector, out float avg, out float min, out float max, out float stdDev)
        {
            int n = _samples.Count;
            double sum = 0d;
            min = float.MaxValue;
            max = float.MinValue;

            for (int i = 0; i < n; i++)
            {
                float v = selector(_samples[i]);
                sum += v;
                if (v < min) min = v;
                if (v > max) max = v;
            }

            avg = (float)(sum / n);

            double varSum = 0d;
            for (int i = 0; i < n; i++)
            {
                double d = selector(_samples[i]) - avg;
                varSum += d * d;
            }

            stdDev = (float)System.Math.Sqrt(varSum / n);
        }

        private static bool WasF9PressedThisFrame()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.f9Key.wasPressedThisFrame)
                return true;
#endif
#if ENABLE_LEGACY_INPUT_MANAGER
            if (Input.GetKeyDown(KeyCode.F9))
                return true;
#endif
            return false;
        }

        private static string SanitizeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name.Replace(' ', '_');
        }

        private void OnGUI()
        {
#if !UNITY_EDITOR && (UNITY_ANDROID || UNITY_IOS)
            return;
#else
            if (!showControlButton)
                return;

#if !UNITY_EDITOR
            if (hideButtonOnDevice)
                return;
#endif

            Rect safe = Screen.safeArea;
            float uiScale = Mathf.Clamp(Mathf.Min(safe.width, safe.height) / 420f, 1f, 3.5f);
            if (_buttonStyle == null)
            {
                _buttonStyle = new GUIStyle(GUI.skin.button)
                {
                    fontStyle = FontStyle.Bold
                };
            }
            _buttonStyle.fontSize = Mathf.RoundToInt(11f * uiScale);

            string label = isRecording
                ? $"STOP REC ({elapsedSeconds:F1}s)"
                : "REC Benchmark [F9]";

            Color prevColor = GUI.backgroundColor;
            GUI.backgroundColor = isRecording ? new Color(0.95f, 0.25f, 0.25f) : new Color(0.15f, 0.65f, 0.45f);

            float margin = 10f * uiScale;
            float btnW = 148f * uiScale;
            float btnH = 22f * uiScale;
            float safeBottomGuiY = Screen.height - safe.yMin;
            float bottomOffsetRatio = safe.width > safe.height ? 0.22f : 0.165f;
            float guiY = Mathf.Max(Screen.height - safe.yMax + margin, safeBottomGuiY - safe.height * bottomOffsetRatio - btnH);
            Rect rect = new Rect(safe.xMax - btnW - margin, guiY, btnW, btnH);
            if (GUI.Button(rect, label, _buttonStyle))
            {
                ToggleRecording();
            }

            GUI.backgroundColor = prevColor;
#endif
        }
    }
}
