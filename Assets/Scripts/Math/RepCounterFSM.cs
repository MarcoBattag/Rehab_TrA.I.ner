using System.Collections.Generic;
using UnityEngine;

namespace RehabTrainer.Math
{
    /// <summary>
    /// Exercise-agnostic states of the repetition-counting finite state machine.
    /// </summary>
    public enum RepState
    {
        Start,
        MovingToPeak,
        Peak,
        ReturningToStart,
        Holding // Used for isometric exercises such as Plank
    }

    /// <summary>
    /// Finite State Machine (FSM) with dual-threshold hysteresis and zero-allocation Rolling Median filtering
    /// for automatic repetition counting:
    /// - Applies a 5-frame Rolling Median to the primary joint angle to reject single-frame pose spikes.
    /// - Applies a 5-frame Rolling Median to the postural match (%) and validates completed repetitions using
    ///   the median quality score across the entire repetition (robust against brief camera/AI glitches).
    /// Also supports isometric hold exercises (e.g. Plank) and inverted angle exercises (e.g. Kettlebell Swing).
    /// All state properties are read-only from outside the class.
    /// </summary>
    public class RepCounterFSM
    {
        private const int RollingWindowSize = 5;
        private const int MaxRepSamples = 600;

        public float StartThresholdDeg { get; private set; }
        public float PeakThresholdDeg { get; private set; }
        public float MinValidMatchPercent { get; private set; }
        public bool IsHoldExercise { get; private set; }
        public bool InvertDirection { get; private set; }

        public RepState CurrentState { get; private set; } = RepState.Start;
        public int RepCount { get; private set; }
        public float HoldSeconds { get; private set; }
        public float FilteredPrimaryAngleDeg { get; private set; }
        public float FilteredMatchPercent { get; private set; } = 100f;

        /// <summary>Median postural match (%) of the last completed or rejected repetition.</summary>
        public float LastRepAverageMatch { get; private set; } = 100f;
        public bool LastRepWasValid { get; private set; } = true;

        /// <summary>True only on the frame a valid repetition is completed.</summary>
        public bool RepJustCompleted { get; private set; }

        /// <summary>True only on the frame a repetition finishes below MinValidMatchPercent.</summary>
        public bool RepJustRejected { get; private set; }

        /// <summary>True only on the frame the user returns to Start after a partial excursion without reaching Peak.</summary>
        public bool ShallowRepJustDetected { get; private set; }

        /// <summary>Current repetition median postural match (%) computed across all accumulated frames.</summary>
        public float CurrentRepAverageMatch => ComputeCurrentRepMedian();

        // Pre-allocated rolling median ring buffers (zero per-frame heap allocations)
        private readonly float[] angleWindow = new float[RollingWindowSize];
        private readonly float[] matchWindow = new float[RollingWindowSize];
        private readonly float[] windowSortScratch = new float[RollingWindowSize];
        private int angleWindowCount;
        private int angleWindowHead;
        private int matchWindowCount;
        private int matchWindowHead;

        // Pre-allocated per-repetition match buffer for exact median quality evaluation
        private readonly List<float> repMatchHistory = new List<float>(128);
        private readonly List<float> repSortScratch = new List<float>(128);
        private float peakProgressReached01;

        public RepCounterFSM(
            float startThresholdDeg = 155f,
            float peakThresholdDeg = 105f,
            float minValidMatchPercent = 75f,
            bool isHoldExercise = false,
            bool invertDirection = false)
        {
            Configure(startThresholdDeg, peakThresholdDeg, minValidMatchPercent, isHoldExercise, invertDirection);
        }

        public void Configure(
            float startThresholdDeg,
            float peakThresholdDeg,
            float minValidMatchPercent = 75f,
            bool isHoldExercise = false,
            bool invertDirection = false)
        {
            StartThresholdDeg = startThresholdDeg;
            PeakThresholdDeg = peakThresholdDeg;
            MinValidMatchPercent = Mathf.Clamp(minValidMatchPercent, 0f, 100f);
            IsHoldExercise = isHoldExercise;
            InvertDirection = invertDirection;
            Reset();
        }

        public void SetMinValidMatchPercent(float minValidMatchPercent)
        {
            MinValidMatchPercent = Mathf.Clamp(minValidMatchPercent, 0f, 100f);
        }

        public void Reset()
        {
            CurrentState = IsHoldExercise ? RepState.Holding : RepState.Start;
            RepCount = 0;
            HoldSeconds = 0f;
            FilteredPrimaryAngleDeg = StartThresholdDeg;
            FilteredMatchPercent = 100f;
            LastRepAverageMatch = 100f;
            LastRepWasValid = true;
            RepJustCompleted = false;
            RepJustRejected = false;
            ShallowRepJustDetected = false;
            angleWindowCount = 0;
            angleWindowHead = 0;
            matchWindowCount = 0;
            matchWindowHead = 0;
            ResetCurrentRepAccumulator();
        }

        /// <summary>
        /// Advances the FSM by one frame given the primary joint angle (degrees) and current match score (0..100%).
        /// Both inputs pass through a 5-frame Rolling Median filter before state transitions and rep validation.
        /// </summary>
        public void Update(float primaryAngleDeg, float currentMatchPercent, float deltaTime)
        {
            RepJustCompleted = false;
            RepJustRejected = false;
            ShallowRepJustDetected = false;

            float filteredAngle = PushRollingMedian(angleWindow, ref angleWindowCount, ref angleWindowHead, primaryAngleDeg);
            float filteredMatch = PushRollingMedian(matchWindow, ref matchWindowCount, ref matchWindowHead, Mathf.Clamp(currentMatchPercent, 0f, 100f));
            FilteredPrimaryAngleDeg = filteredAngle;
            FilteredMatchPercent = filteredMatch;

            if (IsHoldExercise)
            {
                UpdateHoldExercise(filteredMatch, deltaTime);
                return;
            }

            // Standard: angle decreases from Start -> Peak (e.g. Squat 170° -> 90°).
            // Inverted: angle increases from Start -> Peak (e.g. Kettlebell Swing 115° -> 170°).
            bool isAtStart = InvertDirection
                ? filteredAngle <= StartThresholdDeg
                : filteredAngle >= StartThresholdDeg;

            bool isAtPeak = InvertDirection
                ? filteredAngle >= PeakThresholdDeg
                : filteredAngle <= PeakThresholdDeg;

            float totalSpan = Mathf.Max(5f, Mathf.Abs(StartThresholdDeg - PeakThresholdDeg));
            float currentProgress01 = InvertDirection
                ? Mathf.Clamp01((filteredAngle - StartThresholdDeg) / totalSpan)
                : Mathf.Clamp01((StartThresholdDeg - filteredAngle) / totalSpan);

            switch (CurrentState)
            {
                case RepState.Start:
                    if (!isAtStart)
                    {
                        ResetCurrentRepAccumulator();
                        peakProgressReached01 = currentProgress01;
                        AccumulateMatch(filteredMatch);
                        CurrentState = isAtPeak ? RepState.Peak : RepState.MovingToPeak;
                    }
                    break;

                case RepState.MovingToPeak:
                    AccumulateMatch(filteredMatch);
                    if (currentProgress01 > peakProgressReached01)
                        peakProgressReached01 = currentProgress01;

                    if (isAtPeak)
                    {
                        CurrentState = RepState.Peak;
                    }
                    else if (isAtStart)
                    {
                        // User returned to Start before reaching Peak; flag if they attempted a partial rep (>= 38% range)
                        if (peakProgressReached01 >= 0.38f)
                        {
                            ShallowRepJustDetected = true;
                        }
                        ResetCurrentRepAccumulator();
                        CurrentState = RepState.Start;
                    }
                    break;

                case RepState.Peak:
                    AccumulateMatch(filteredMatch);
                    if (!isAtPeak)
                    {
                        CurrentState = isAtStart ? CompleteRepetition() : RepState.ReturningToStart;
                    }
                    break;

                case RepState.ReturningToStart:
                    AccumulateMatch(filteredMatch);
                    if (isAtStart)
                    {
                        CurrentState = CompleteRepetition();
                    }
                    else if (isAtPeak)
                    {
                        // Dropped back into Peak before completing the return
                        CurrentState = RepState.Peak;
                    }
                    break;

                default:
                    CurrentState = RepState.Start;
                    break;
            }
        }

        private void UpdateHoldExercise(float filteredMatchPercent, float deltaTime)
        {
            CurrentState = RepState.Holding;
            if (filteredMatchPercent >= MinValidMatchPercent)
            {
                int prevSeconds = Mathf.FloorToInt(HoldSeconds);
                HoldSeconds += Mathf.Max(0f, deltaTime);
                int currSeconds = Mathf.FloorToInt(HoldSeconds);

                // For isometric holds (e.g. Plank), RepCount tracks completed valid hold seconds
                if (currSeconds > prevSeconds)
                {
                    RepCount = currSeconds;
                    RepJustCompleted = true;
                    LastRepWasValid = true;
                    LastRepAverageMatch = filteredMatchPercent;
                }
            }
        }

        private RepState CompleteRepetition()
        {
            LastRepAverageMatch = ComputeCurrentRepMedian();

            if (LastRepAverageMatch >= MinValidMatchPercent)
            {
                RepCount++;
                LastRepWasValid = true;
                RepJustCompleted = true;
            }
            else
            {
                LastRepWasValid = false;
                RepJustRejected = true;
            }

            ResetCurrentRepAccumulator();
            return RepState.Start;
        }

        private void AccumulateMatch(float matchPercent)
        {
            if (repMatchHistory.Count < MaxRepSamples)
            {
                repMatchHistory.Add(Mathf.Clamp(matchPercent, 0f, 100f));
            }
        }

        private void ResetCurrentRepAccumulator()
        {
            repMatchHistory.Clear();
            peakProgressReached01 = 0f;
        }

        private float PushRollingMedian(float[] ringBuffer, ref int count, ref int head, float value)
        {
            ringBuffer[head] = value;
            head = (head + 1) % RollingWindowSize;
            if (count < RollingWindowSize)
                count++;

            for (int i = 0; i < count; i++)
                windowSortScratch[i] = ringBuffer[i];

            // Insertion sort on <= 5 elements (zero allocations)
            for (int i = 1; i < count; i++)
            {
                float key = windowSortScratch[i];
                int j = i - 1;
                while (j >= 0 && windowSortScratch[j] > key)
                {
                    windowSortScratch[j + 1] = windowSortScratch[j];
                    j--;
                }
                windowSortScratch[j + 1] = key;
            }

            int mid = count / 2;
            return (count & 1) == 1
                ? windowSortScratch[mid]
                : (windowSortScratch[mid - 1] + windowSortScratch[mid]) * 0.5f;
        }

        private float ComputeCurrentRepMedian()
        {
            int n = repMatchHistory.Count;
            if (n == 0)
                return 100f;

            repSortScratch.Clear();
            for (int i = 0; i < n; i++)
                repSortScratch.Add(repMatchHistory[i]);

            repSortScratch.Sort();

            int mid = n / 2;
            return (n & 1) == 1
                ? repSortScratch[mid]
                : (repSortScratch[mid - 1] + repSortScratch[mid]) * 0.5f;
        }
    }
}
