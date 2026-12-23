// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Transport/Clock
// Purpose: IFoxgloveClock that follows Unity game time instead of system time.

using System;
using System.Threading;

namespace Unity.FoxgloveSDK.Transport
{
    /// <summary>
    /// Maps Unity game time to Unix nanoseconds from one fixed anchor.
    /// Unity time is only read on the thread that created the clock. Other
    /// threads get the last value that was read there.
    /// </summary>
    internal sealed class SimulationClock : IFoxgloveClock
    {
        private const double NanosPerSecond = 1e9;

        private readonly Func<double> _unitySeconds;
        private readonly double _epochUnitySeconds;
        private readonly ulong _epochUnixNs;
        private readonly int _ownerThreadId;
        private ulong _lastNs;

        /// <summary>Anchors the current Unity time to <paramref name="epochUnixNs"/>.</summary>
        internal SimulationClock(Func<double> unitySeconds, ulong epochUnixNs)
        {
            _unitySeconds = unitySeconds ?? throw new ArgumentNullException(nameof(unitySeconds));
            _epochUnitySeconds = unitySeconds();
            _epochUnixNs = epochUnixNs;
            _lastNs = epochUnixNs;
            _ownerThreadId = Environment.CurrentManagedThreadId;
        }

        /// <summary>Current simulation time. It never goes back.</summary>
        public ulong NowNs
        {
            get
            {
                if (Environment.CurrentManagedThreadId == _ownerThreadId)
                {
                    var nowNs = ToUnixNs(_unitySeconds());
                    if (nowNs > _lastNs)
                        Volatile.Write(ref _lastNs, nowNs);
                }

                return Volatile.Read(ref _lastNs);
            }
        }

        /// <summary>Converts a Unity timestamp, which may be older than the anchor.</summary>
        internal ulong ToUnixNs(double unitySeconds)
        {
            var deltaNs = Math.Round((unitySeconds - _epochUnitySeconds) * NanosPerSecond);
            if (deltaNs < 0d)
                return -deltaNs < _epochUnixNs ? _epochUnixNs - (ulong)-deltaNs : 0UL;

            return deltaNs < ulong.MaxValue - _epochUnixNs
                ? _epochUnixNs + (ulong)deltaNs
                : ulong.MaxValue;
        }
    }
}
