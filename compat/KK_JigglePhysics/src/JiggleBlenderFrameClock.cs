using UnityEngine;

namespace KksJigglePhysics
{
    internal struct JiggleBlenderFrameAdvance
    {
        public int StepCount;
        public long FirstLogicalFrame;
        public int SkippedForLargeJump;
    }

    internal sealed class JiggleBlenderFrameClock
    {
        private const double PhaseEpsilon = 0.0000001;
        private double _realtimePhase;
        private int _capturePhaseNumerator;
        private int _captureFrameRate;
        private bool _capturePhaseActive;
        private long _logicalFrameIndex;

        private static int _activeCaptureFrameRate;

        public static bool IsCaptureActive { get { return _activeCaptureFrameRate > 0; } }
        public static int CaptureFrameRate { get { return _activeCaptureFrameRate; } }
        public long LogicalFrameIndex { get { return _logicalFrameIndex; } }

        public static void RefreshCaptureState()
        {
            _activeCaptureFrameRate = Mathf.Max(0, Time.captureFramerate);
        }

        public static void ResetCaptureState()
        {
            _activeCaptureFrameRate = 0;
        }

        public JiggleBlenderFrameAdvance Advance(float realtimeDelta, int blenderRate, bool captureActive, int captureRate)
        {
            blenderRate = Mathf.Max(1, blenderRate);
            int steps;
            int skipped = 0;
            if (captureActive)
            {
                captureRate = Mathf.Max(1, captureRate);
                EnterOrConvertCapture(captureRate);
                _capturePhaseNumerator += blenderRate;
                steps = _capturePhaseNumerator / captureRate;
                _capturePhaseNumerator %= captureRate;
            }
            else
            {
                LeaveCapture();
                _realtimePhase += Mathf.Max(0f, realtimeDelta) * blenderRate;
                int due = (int)System.Math.Floor(_realtimePhase + PhaseEpsilon);
                _realtimePhase = System.Math.Max(0.0, _realtimePhase - due);
                if (due > 4)
                {
                    skipped = due - 1;
                    steps = 1;
                }
                else
                    steps = due;
            }

            JiggleBlenderFrameAdvance result = new JiggleBlenderFrameAdvance
            {
                StepCount = steps,
                FirstLogicalFrame = _logicalFrameIndex + 1,
                SkippedForLargeJump = skipped
            };
            _logicalFrameIndex += steps;
            return result;
        }

        public void Reset()
        {
            _realtimePhase = 0.0;
            _capturePhaseNumerator = 0;
            _captureFrameRate = 0;
            _capturePhaseActive = false;
            _logicalFrameIndex = 0;
        }

        private void EnterOrConvertCapture(int captureRate)
        {
            if (!_capturePhaseActive)
            {
                _capturePhaseNumerator = Mathf.Clamp(
                    Mathf.RoundToInt((float)_realtimePhase * captureRate), 0, captureRate - 1);
                _realtimePhase = 0.0;
                _captureFrameRate = captureRate;
                _capturePhaseActive = true;
                return;
            }
            if (_captureFrameRate == captureRate)
                return;
            float normalized = _captureFrameRate > 0
                ? (float)_capturePhaseNumerator / _captureFrameRate
                : 0f;
            _capturePhaseNumerator = Mathf.Clamp(
                Mathf.RoundToInt(normalized * captureRate), 0, captureRate - 1);
            _captureFrameRate = captureRate;
        }

        private void LeaveCapture()
        {
            if (!_capturePhaseActive)
                return;
            _realtimePhase = _captureFrameRate > 0
                ? (double)_capturePhaseNumerator / _captureFrameRate
                : 0.0;
            _capturePhaseNumerator = 0;
            _captureFrameRate = 0;
            _capturePhaseActive = false;
        }
    }

    internal sealed class JiggleRendererOutputClock
    {
        private double _realtimePhase;
        private int _capturePhaseNumerator;
        private int _captureFrameRate;
        private bool _capturePhaseActive;
        private bool _firstUpdate = true;

        public bool Advance(float realtimeDelta, int outputRate, bool captureActive, int captureRate)
        {
            outputRate = Mathf.Max(1, outputRate);
            if (_firstUpdate)
            {
                _firstUpdate = false;
                SynchronizeMode(captureActive, captureRate);
                return true;
            }
            if (captureActive)
            {
                captureRate = Mathf.Max(1, captureRate);
                EnterOrConvertCapture(captureRate);
                _capturePhaseNumerator += outputRate;
                bool due = _capturePhaseNumerator >= captureRate;
                _capturePhaseNumerator %= captureRate;
                return due;
            }
            LeaveCapture();
            _realtimePhase += Mathf.Max(0f, realtimeDelta) * outputRate;
            int dueFrames = (int)System.Math.Floor(_realtimePhase + 0.0000001);
            if (dueFrames <= 0)
                return false;
            _realtimePhase = System.Math.Max(0.0, _realtimePhase - dueFrames);
            return true;
        }

        public void Reset()
        {
            _realtimePhase = 0.0;
            _capturePhaseNumerator = 0;
            _captureFrameRate = 0;
            _capturePhaseActive = false;
            _firstUpdate = true;
        }

        private void SynchronizeMode(bool captureActive, int captureRate)
        {
            if (captureActive)
                EnterOrConvertCapture(Mathf.Max(1, captureRate));
            else
                LeaveCapture();
        }

        private void EnterOrConvertCapture(int captureRate)
        {
            if (!_capturePhaseActive)
            {
                _capturePhaseNumerator = Mathf.Clamp(
                    Mathf.RoundToInt((float)_realtimePhase * captureRate), 0, captureRate - 1);
                _realtimePhase = 0.0;
                _captureFrameRate = captureRate;
                _capturePhaseActive = true;
                return;
            }
            if (_captureFrameRate == captureRate)
                return;
            float normalized = _captureFrameRate > 0
                ? (float)_capturePhaseNumerator / _captureFrameRate
                : 0f;
            _capturePhaseNumerator = Mathf.Clamp(
                Mathf.RoundToInt(normalized * captureRate), 0, captureRate - 1);
            _captureFrameRate = captureRate;
        }

        private void LeaveCapture()
        {
            if (!_capturePhaseActive)
                return;
            _realtimePhase = _captureFrameRate > 0
                ? (double)_capturePhaseNumerator / _captureFrameRate
                : 0.0;
            _capturePhaseNumerator = 0;
            _captureFrameRate = 0;
            _capturePhaseActive = false;
        }
    }
}
