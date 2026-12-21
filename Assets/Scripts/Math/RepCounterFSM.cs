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
    /// Finite State Machine (FSM) with dual-threshold hysteresis for automatic repetition counting.
    /// Accumulates postural match (%) throughout each repetition and increments <see cref="RepCount"/>
    /// only when the repetition average meets the required threshold (default: 75%).
    /// Also supports isometric hold exercises (e.g. Plank) and inverted angle exercises (e.g. Kettlebell Swing).
    /// All state properties are read-only from outside the class.
    /// </summary>
    public class RepCounterFSM
    {
        public float StartThresholdDeg { get; private set; }
        public float PeakThresholdDeg { get; private set; }
        public float MinValidMatchPercent { get; private set; }
        public bool IsHoldExercise { get; private set; }
        public bool InvertDirection { get; private set; }

        public RepState CurrentState { get; private set; } = RepState.Start;
        public int RepCount { get; private set; }
        public float HoldSeconds { get; private set; }
        public float LastRepAverageMatch { get; private set; } = 100f;
        public bool LastRepWasValid { get; private set; } = true;

        /// <summary>True only on the frame a valid repetition is completed.</summary>
        public bool RepJustCompleted { get; private set; }

        /// <summary>True only on the frame a repetition finishes below MinValidMatchPercent.</summary>
        public bool RepJustRejected { get; private set; }

        /// <summary>True only on the frame the user returns to Start after a partial excursion without reaching Peak.</summary>
        public bool ShallowRepJustDetected { get; private set; }

        public float CurrentRepAverageMatch =>
            repMatchSamples > 0 ? repMatchSum / repMatchSamples : 100f;

        private float repMatchSum;
        private int repMatchSamples;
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

        public void Reset()
        {
            CurrentState = IsHoldExercise ? RepState.Holding : RepState.Start;
            RepCount = 0;
            HoldSeconds = 0f;
            LastRepAverageMatch = 100f;
            LastRepWasValid = true;
            RepJustCompleted = false;
            RepJustRejected = false;
            ShallowRepJustDetected = false;
            ResetCurrentRepAccumulator();
        }

        /// <summary>
        /// Advances the FSM by one frame given the primary joint angle (degrees) and current match score (0..100%).
        /// </summary>
        public void Update(float primaryAngleDeg, float currentMatchPercent, float deltaTime)
        {
            RepJustCompleted = false;
            RepJustRejected = false;
            ShallowRepJustDetected = false;

            if (IsHoldExercise)
            {
                UpdateHoldExercise(currentMatchPercent, deltaTime);
                return;
            }

            // Standard: angle decreases from Start -> Peak (e.g. Squat 170° -> 90°).
            // Inverted: angle increases from Start -> Peak (e.g. Kettlebell Swing 115° -> 170°).
            bool isAtStart = InvertDirection
                ? primaryAngleDeg <= StartThresholdDeg
                : primaryAngleDeg >= StartThresholdDeg;

            bool isAtPeak = InvertDirection
                ? primaryAngleDeg >= PeakThresholdDeg
                : primaryAngleDeg <= PeakThresholdDeg;

            float totalSpan = Mathf.Max(5f, Mathf.Abs(StartThresholdDeg - PeakThresholdDeg));
            float currentProgress01 = InvertDirection
                ? Mathf.Clamp01((primaryAngleDeg - StartThresholdDeg) / totalSpan)
                : Mathf.Clamp01((StartThresholdDeg - primaryAngleDeg) / totalSpan);

            switch (CurrentState)
            {
                case RepState.Start:
                    if (!isAtStart)
                    {
                        ResetCurrentRepAccumulator();
                        peakProgressReached01 = currentProgress01;
                        AccumulateMatch(currentMatchPercent);
                        CurrentState = isAtPeak ? RepState.Peak : RepState.MovingToPeak;
                    }
                    break;

                case RepState.MovingToPeak:
                    AccumulateMatch(currentMatchPercent);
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
                    AccumulateMatch(currentMatchPercent);
                    if (!isAtPeak)
                    {
                        CurrentState = isAtStart ? CompleteRepetition() : RepState.ReturningToStart;
                    }
                    break;

                case RepState.ReturningToStart:
                    AccumulateMatch(currentMatchPercent);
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

        private void UpdateHoldExercise(float currentMatchPercent, float deltaTime)
        {
            CurrentState = RepState.Holding;
            if (currentMatchPercent >= MinValidMatchPercent)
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
                    LastRepAverageMatch = currentMatchPercent;
                }
            }
        }

        private RepState CompleteRepetition()
        {
            LastRepAverageMatch = CurrentRepAverageMatch;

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
            repMatchSum += Mathf.Clamp(matchPercent, 0f, 100f);
            repMatchSamples++;
        }

        private void ResetCurrentRepAccumulator()
        {
            repMatchSum = 0f;
            repMatchSamples = 0;
            peakProgressReached01 = 0f;
        }
    }
}
