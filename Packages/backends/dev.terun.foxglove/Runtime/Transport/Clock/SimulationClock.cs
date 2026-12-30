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
    /// Gives system time until <see cref="Start"/>, and from then on Unity game
    /// time as Unix nanoseconds. Unity time is only read on the thread that
    /// created the clock. Other threads get the last value that was read there.
    /// </summary>
    internal sealed class SimulationClock : IFoxgloveClock
    {
        private const double NanosPerSecond = 1e9;

        private readonly Func<double> _unitySeconds;
        private readonly IFoxgloveClock _systemClock;
        private readonly int _ownerThreadId;
        private double _epochUnitySeconds;
        private ulong _epochUnixNs;
        private ulong _lastNs;

        internal SimulationClock(Func<double> unitySeconds, IFoxgloveClock systemClock)
        {
            _unitySeconds = unitySeconds ?? throw new ArgumentNullException(nameof(unitySeconds));
            _systemClock = systemClock ?? throw new ArgumentNullException(nameof(systemClock));
            _lastNs = systemClock.NowNs;
            _ownerThreadId = Environment.CurrentManagedThreadId;
        }

        /// <summary>
        /// Continues from the current time with Unity game time. Later calls do nothing.
        /// Do not call it from Awake, where Unity time is not defined.
        /// </summary>
        internal void Start()
        {
            if (IsStarted)
                return;

            _epochUnixNs = NowNs;
            _epochUnitySeconds = _unitySeconds();
            IsStarted = true;
        }

        /// <summary>True from the first <see cref="Start"/> on.</summary>
        internal bool IsStarted { get; private set; }

        /// <summary>Current time. It never goes back.</summary>
        public ulong NowNs
        {
            get
            {
                if (Environment.CurrentManagedThreadId == _ownerThreadId)
                {
                    var nowNs = IsStarted ? ToUnixNs(_unitySeconds()) : _systemClock.NowNs;
                    if (nowNs > _lastNs)
                        Volatile.Write(ref _lastNs, nowNs);
                }

                return Volatile.Read(ref _lastNs);
            }
        }

        /// <summary>
        /// Converts a Unity timestamp, which may be older than the start. Before the
        /// start, and for a value that is not a number, it gives the last time.
        /// </summary>
        internal ulong ToUnixNs(double unitySeconds)
        {
            if (!IsStarted || double.IsNaN(unitySeconds))
                return Volatile.Read(ref _lastNs);

            var deltaNs = Math.Round((unitySeconds - _epochUnitySeconds) * NanosPerSecond);
            if (deltaNs < 0d)
                return -deltaNs < _epochUnixNs ? _epochUnixNs - (ulong)-deltaNs : 0UL;

            return deltaNs < ulong.MaxValue - _epochUnixNs
                ? _epochUnixNs + (ulong)deltaNs
                : ulong.MaxValue;
        }
    }
}
