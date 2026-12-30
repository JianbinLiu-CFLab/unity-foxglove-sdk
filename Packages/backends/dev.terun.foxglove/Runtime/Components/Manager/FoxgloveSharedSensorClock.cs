// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>
    /// Maintains the manager-level sensor clock epoch shared by LiDAR, IMU, and camera publishers.
    /// This helper is main-thread-only and intentionally not synchronized; callers
    /// must invoke it from the Unity owner thread that samples sensor timestamps.
    /// </summary>
    internal sealed class FoxgloveSharedSensorClock
    {
        private const ulong NanosPerSecond = 1_000_000_000UL;

        private bool _usesSimulationTime;
        private bool _initialized;
        private ulong _epochUnixNs;
        private double _epochPhysSeconds;
        private int _generation;
        public int Generation => _generation;
        public bool IsInitialized => _initialized;

        /// <summary>
        /// Selects the timeline of the sensors. A change resets the clock, so sensors
        /// that keep an epoch of their own read the time again.
        /// </summary>
        internal void SelectTimeline(bool usesSimulationTime)
        {
            if (_usesSimulationTime == usesSimulationTime)
                return;

            _usesSimulationTime = usesSimulationTime;
            Reset();
        }

        /// <summary>
        /// Converts a Unity physics timestamp to a monotonic Unix nanosecond timestamp.
        /// </summary>
        public ulong GetUnixTime(double physicsTimeSeconds, ulong nowNs)
        {
            if (!_initialized)
            {
                _initialized = true;
                _epochPhysSeconds = physicsTimeSeconds;
                _epochUnixNs = nowNs;
            }

            var deltaSeconds = physicsTimeSeconds - _epochPhysSeconds;
            if (deltaSeconds <= 0d)
                return _epochUnixNs;

            var deltaNs = System.Math.Round(deltaSeconds * NanosPerSecond);
            if (double.IsNaN(deltaNs) || double.IsInfinity(deltaNs) || deltaNs < 0d || deltaNs > ulong.MaxValue)
                return ulong.MaxValue;

            var remaining = ulong.MaxValue - _epochUnixNs;
            if (deltaNs > remaining)
                return ulong.MaxValue;

            return _epochUnixNs + (ulong)deltaNs;
        }

        /// <summary>Clears the epoch so the next sample re-anchors the clock.</summary>
        public void Reset()
        {
            _generation++;
            _initialized = false;
            _epochUnixNs = 0UL;
            _epochPhysSeconds = 0d;
        }
    }
}
