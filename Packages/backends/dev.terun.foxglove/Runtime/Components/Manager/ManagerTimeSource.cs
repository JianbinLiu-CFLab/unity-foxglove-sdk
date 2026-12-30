// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Clocks behind FoxgloveManager's time source option.

using System.Globalization;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using UnityEngine;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>
    /// Owns the simulation clock of the current Play session. Managers and runtimes
    /// share it, so a server restart or a scene load does not move time.
    /// </summary>
    internal static class ManagerTimeSource
    {
        private const ulong SensorDriftWarningNs = 500_000_000UL;

        private static SimulationClock _simulationClock;
        private static bool _sensorDriftWarned;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _simulationClock = null;
            _sensorDriftWarned = false;
        }

        /// <summary>Returns the clock for a new runtime. Call it on the main thread only.</summary>
        internal static IFoxgloveClock CreatePublishClock(FoxgloveTimeSource source)
        {
            if (source != FoxgloveTimeSource.Simulation)
                return new SystemClock();

            return _simulationClock ??= new SimulationClock(() => Time.timeAsDouble, new SystemClock());
        }

        /// <summary>
        /// Moves the simulation clock from system time to Unity game time. Call it from
        /// Start, because Unity time is not defined in Awake.
        /// </summary>
        internal static void StartSimulation() => _simulationClock?.Start();

        /// <summary>Current time when no runtime exists.</summary>
        internal static ulong NowNs(FoxgloveTimeSource source)
            => source == FoxgloveTimeSource.Simulation && _simulationClock != null
                ? _simulationClock.NowNs
                : FoxgloveTimeUtil.NowUnixTimeNs();

        /// <summary>
        /// Converts a Unity physics time for sensors. If the Manager does not follow game time,
        /// or simulation time has not started, the first call ties the physics time to
        /// <paramref name="nowNs"/>.
        /// </summary>
        internal static ulong GetSensorUnixNs(
            bool followsGameTime,
            double physicsTimeSeconds,
            ulong nowNs,
            FoxgloveSharedSensorClock systemSensorClock)
            => SelectSensorTimeline(followsGameTime, systemSensorClock)
                ? _simulationClock.ToUnixNs(physicsTimeSeconds)
                : systemSensorClock.GetUnixTime(physicsTimeSeconds, nowNs);

        /// <summary>Changes whenever sensors must read the time again.</summary>
        internal static int GetSensorGeneration(bool followsGameTime, FoxgloveSharedSensorClock systemSensorClock)
        {
            SelectSensorTimeline(followsGameTime, systemSensorClock);
            return systemSensorClock.Generation;
        }

        private static bool SelectSensorTimeline(bool followsGameTime, FoxgloveSharedSensorClock systemSensorClock)
        {
            var usesSimulationTime = followsGameTime && _simulationClock?.IsStarted == true;
            systemSensorClock.SelectTimeline(usesSimulationTime);
            return usesSimulationTime;
        }

        /// <summary>
        /// Warns once when sensors and other messages no longer share one timeline. Call it every
        /// frame, because a sensor may ask for the time only once and then count on by itself.
        /// </summary>
        internal static void CheckSensorDrift(
            FoxgloveTimeSource source,
            ulong nowNs,
            bool playbackOwnsTime,
            FoxgloveSharedSensorClock systemSensorClock)
        {
            if (_sensorDriftWarned
                || playbackOwnsTime
                || source == FoxgloveTimeSource.Simulation
                || !systemSensorClock.IsInitialized)
                return;

            var sensorNs = systemSensorClock.GetUnixTime(Time.fixedTimeAsDouble, nowNs);
            var behind = nowNs > sensorNs;
            var driftNs = behind ? nowNs - sensorNs : sensorNs - nowNs;
            if (driftNs <= SensorDriftWarningNs)
                return;

            _sensorDriftWarned = true;
            Debug.LogWarning(string.Format(
                CultureInfo.InvariantCulture,
                "[Foxglove] Sensor timestamps are {0:0.0} s {1} the timestamps of other messages. " +
                "Unity game time was paused, scaled, or skipped, but system time was not. " +
                "If Unity is the simulator, set Time Source to Simulation on FoxgloveManager.",
                driftNs / 1e9,
                behind ? "behind" : "ahead of"));
        }
    }
}
