#if MANAGER_PRODUCTION_BOUNDARY
// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Manager
// Purpose: Time source selection for Manager timestamps, sensors, and publisher cadence.

using System;
using System.Reflection;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using UnityEngine;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Manager
{
    /// <summary>Runs the production time source with stubbed Unity time.</summary>
    public sealed class ManagerTimeSourceTests : IDisposable
    {
        private const ulong HalfSecondNs = 500_000_000UL;
        private readonly FoxgloveSharedSensorClock _systemSensorClock = new FoxgloveSharedSensorClock();

        public ManagerTimeSourceTests() => ResetUnityTime();

        public void Dispose() => ResetUnityTime();

        [Fact]
        public void SystemSourceNeverUsesUnityTime()
        {
            Time.timeAsDouble = 100d;
            var clock = ManagerTimeSource.CreatePublishClock(FoxgloveTimeSource.System);

            Assert.IsType<SystemClock>(clock);
            AssertCloseToSystemTime(ManagerTimeSource.NowNs(FoxgloveTimeSource.System));
        }

        [Fact]
        public void SimulationStartsAtSystemTimeAndThenFollowsUnityTime()
        {
            Time.timeAsDouble = 4d;
            AssertCloseToSystemTime(ManagerTimeSource.NowNs(FoxgloveTimeSource.Simulation));

            var clock = ManagerTimeSource.CreatePublishClock(FoxgloveTimeSource.Simulation);
            var startNs = clock.NowNs;
            AssertCloseToSystemTime(startNs);

            Time.timeAsDouble = 4.5d;
            Assert.Equal(startNs + HalfSecondNs, clock.NowNs);
            Assert.Equal(startNs + HalfSecondNs, ManagerTimeSource.NowNs(FoxgloveTimeSource.Simulation));
        }

        [Fact]
        public void SecondRuntimeContinuesTheSameSimulationTime()
        {
            var first = ManagerTimeSource.CreatePublishClock(FoxgloveTimeSource.Simulation);
            var startNs = first.NowNs;
            Time.timeAsDouble = 60d;

            var second = ManagerTimeSource.CreatePublishClock(FoxgloveTimeSource.Simulation);

            Assert.Equal(startNs + 60_000_000_000UL, second.NowNs);
        }

        [Fact]
        public void SensorTimeSharesTheTimelineOfPublishedMessages()
        {
            var clock = ManagerTimeSource.CreatePublishClock(FoxgloveTimeSource.Simulation);
            Time.timeAsDouble = 2.013d;

            var sensorNs = SensorNs(FoxgloveTimeSource.Simulation, 2d, clock.NowNs);

            Assert.Equal(clock.NowNs - 13_000_000UL, sensorNs);
        }

        [Theory]
        [InlineData(FoxgloveTimeSource.System)]
        [InlineData(FoxgloveTimeSource.Simulation)]
        public void SensorTimeFollowsThePlaybackPosition(FoxgloveTimeSource source)
        {
            ManagerTimeSource.CreatePublishClock(source);

            Assert.Equal(5_000UL, SensorNs(source, 2d, 5_000UL, playbackOwnsTime: true));
            Assert.Equal(5_000UL + HalfSecondNs, SensorNs(source, 2.5d, 9_000_000_000UL, playbackOwnsTime: true));
        }

        [Fact]
        public void SystemSensorTimeKeepsItsAnchor()
        {
            Assert.Equal(1_000UL, SensorNs(FoxgloveTimeSource.System, 1d, 1_000UL));
            Assert.Equal(1_000UL + HalfSecondNs, SensorNs(FoxgloveTimeSource.System, 1.5d, 9 * HalfSecondNs));
        }

        [Fact]
        public void SensorThatReadsTimeOnlyOnceStillGetsOneDriftWarning()
        {
            const ulong startNs = 1_000_000_000_000UL;
            SensorNs(FoxgloveTimeSource.System, 1d, startNs);

            Assert.Equal(0, WarningsAfterFrame(FoxgloveTimeSource.System, 1.5d, startNs + 2 * HalfSecondNs));
            Assert.Equal(1, WarningsAfterFrame(FoxgloveTimeSource.System, 1.5d, startNs + 2 * HalfSecondNs + 1UL));
            Assert.Contains("behind", Debug.LastWarning);
            Assert.Contains("Time Source", Debug.LastWarning);
            Assert.Equal(0, WarningsAfterFrame(FoxgloveTimeSource.System, 1.5d, startNs + 9 * HalfSecondNs));
        }

        [Fact]
        public void SensorTimeThatRunsAheadGetsTheDriftWarning()
        {
            SensorNs(FoxgloveTimeSource.System, 0d, 1_000UL);

            Assert.Equal(1, WarningsAfterFrame(FoxgloveTimeSource.System, 10d, 1_000_000_000UL));
            Assert.Contains("ahead of", Debug.LastWarning);
        }

        [Fact]
        public void NoDriftWarningWithoutSensorsInSimulationOrDuringPlayback()
        {
            Assert.Equal(0, WarningsAfterFrame(FoxgloveTimeSource.System, 10d, 1_000UL));

            SensorNs(FoxgloveTimeSource.System, 0d, 1_000UL);
            Assert.Equal(0, WarningsAfterFrame(FoxgloveTimeSource.Simulation, 10d, 1_000UL));
            Assert.Equal(0, WarningsAfterFrame(FoxgloveTimeSource.System, 10d, 1_000UL, playbackOwnsTime: true));
        }

        [Fact]
        public void NewPlaySessionStartsANewClock()
        {
            ManagerTimeSource.CreatePublishClock(FoxgloveTimeSource.Simulation);
            Time.timeAsDouble = 3600d;
            Assert.True(ManagerTimeSource.NowNs(FoxgloveTimeSource.Simulation)
                        > FoxgloveTimeUtil.NowUnixTimeNs() + 3_000_000_000_000UL);

            ResetUnityTime();

            AssertCloseToSystemTime(
                ManagerTimeSource.CreatePublishClock(FoxgloveTimeSource.Simulation).NowNs);
        }

        [Theory]
        [InlineData(FoxgloveTimeSource.System, true)]
        [InlineData(FoxgloveTimeSource.Simulation, false)]
        public void PublisherCadenceFollowsTheSelectedSource(FoxgloveTimeSource source, bool publishesWhileGameTimeStops)
        {
            var publisher = new CadencePublisher(new FoxgloveManager { TimeSource = source });
            Assert.True(publisher.IsDue());

            Time.unscaledTimeAsDouble = 10d;
            Assert.Equal(publishesWhileGameTimeStops, publisher.IsDue());

            Time.unscaledTimeAsDouble = 20d;
            Time.timeAsDouble = 10d;
            Assert.True(publisher.IsDue());
        }

        [Fact]
        public void PublisherWithoutManagerKeepsUnscaledCadence()
        {
            var publisher = new CadencePublisher(null);
            Assert.True(publisher.IsDue());

            Time.unscaledTimeAsDouble = 10d;
            Assert.True(publisher.IsDue());
        }

        private ulong SensorNs(
            FoxgloveTimeSource source, double physicsTimeSeconds, ulong nowNs, bool playbackOwnsTime = false)
            => ManagerTimeSource.GetSensorUnixNs(
                source, physicsTimeSeconds, nowNs, playbackOwnsTime, _systemSensorClock);

        private int WarningsAfterFrame(
            FoxgloveTimeSource source, double physicsTimeSeconds, ulong nowNs, bool playbackOwnsTime = false)
        {
            Debug.Reset();
            Time.fixedTimeAsDouble = physicsTimeSeconds;
            ManagerTimeSource.CheckSensorDrift(source, nowNs, playbackOwnsTime, _systemSensorClock);
            return Debug.WarningCount;
        }

        private static void ResetUnityTime()
        {
            Time.timeAsDouble = 0d;
            Time.unscaledTimeAsDouble = 0d;
            Time.fixedTimeAsDouble = 0d;
            typeof(ManagerTimeSource)
                .GetMethod("ResetStaticState", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, null);
        }

        private static void AssertCloseToSystemTime(ulong unixNs)
        {
            var systemNs = FoxgloveTimeUtil.NowUnixTimeNs();
            Assert.InRange(unixNs, systemNs - 5_000_000_000UL, systemNs + 5_000_000_000UL);
        }

        private sealed class CadencePublisher : FoxglovePublisherBase
        {
            public CadencePublisher(FoxgloveManager manager) => _manager = manager;

            protected override string SchemaName => "manager.cadence";

            public bool IsDue() => ShouldPublishNow();
        }
    }
}
#endif
