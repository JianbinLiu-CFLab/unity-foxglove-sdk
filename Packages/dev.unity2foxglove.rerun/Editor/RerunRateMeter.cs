// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor
// Purpose: Measures how often a publisher really publishes.

namespace Unity.RerunSDK.Editor
{
    internal sealed class RerunRateMeter
    {
        private const double ShortestWindowSeconds = 1;
        private const double LongestWindowSeconds = 10;

        private double _windowStart = double.NaN;
        private double _rate = double.NaN;
        private long _countAtStart;

        /// <summary>Returns the last measured rate in Hz, or NaN before the first one is known.</summary>
        internal double Measure(double time, long count)
        {
            if (double.IsNaN(_windowStart) || count < _countAtStart)
            {
                _rate = double.NaN;
                StartWindow(time, count);
                return _rate;
            }

            // Slow publishers are measured from one row to the next, so that 0.2 Hz does not flicker between 0 and 1.
            var elapsed = time - _windowStart;
            if (elapsed >= LongestWindowSeconds || elapsed >= ShortestWindowSeconds && count > _countAtStart)
            {
                _rate = (count - _countAtStart) / elapsed;
                StartWindow(time, count);
            }
            return _rate;
        }

        private void StartWindow(double time, long count)
        {
            _windowStart = time;
            _countAtStart = count;
        }
    }
}
