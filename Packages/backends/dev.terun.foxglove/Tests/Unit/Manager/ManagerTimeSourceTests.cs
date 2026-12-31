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

namespace Unity.FoxgloveSDK.UnitTests.Manager
{
    /// <summary>Runs the production time source with stubbed Unity time.</summary>
    public sealed class ManagerTimeSourceTests : IDisposable
    {
        private const ulong HalfSecondNs = 500_000_000UL;
        private const BindingFlags PublisherMembers = BindingFlags.Instance | BindingFlags.NonPublic;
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
            Time.timeAsDouble = 4_000d;
            AssertCloseToSystemTime(clock.NowNs);

            Time.timeAsDouble = 4d;
            ManagerTimeSource.StartSimulation();
            var startNs = clock.NowNs;
            AssertCloseToSystemTime(startNs);

            Time.timeAsDouble = 4.5d;
            Assert.Equal(startNs + HalfSecondNs, clock.NowNs);
            Assert.Equal(startNs + HalfSecondNs, ManagerTimeSource.NowNs(FoxgloveTimeSource.Simulation));
        }

        [Fact]
        public void SecondRuntimeContinuesTheSameSimulationTime()
        {
            var startNs = StartSimulationClock().NowNs;
            Time.timeAsDouble = 60d;

            var second = StartSimulationClock();

            Assert.Equal(startNs + 60_000_000_000UL, second.NowNs);
        }

        [Fact]
        public void SensorTimeSharesTheTimelineOfPublishedMessages()
        {
            var clock = StartSimulationClock();
            Time.timeAsDouble = 2.013d;

            var sensorNs = SensorNs(2d, clock.NowNs, followsGameTime: true);

            Assert.Equal(clock.NowNs - 13_000_000UL, sensorNs);
        }

        [Fact]
        public void SensorTimeKeepsItsAnchorWhileTheManagerDoesNotFollowGameTime()
        {
            StartSimulationClock();

            Assert.Equal(1_000UL, SensorNs(1d, 1_000UL));
            Assert.Equal(1_000UL + HalfSecondNs, SensorNs(1.5d, 9 * HalfSecondNs));
        }

        [Fact]
        public void SensorsReadTheTimeAgainAfterEveryChangeOfTheTimeline()
        {
            var clock = ManagerTimeSource.CreatePublishClock(FoxgloveTimeSource.Simulation);
            SensorNs(0d, 1_000UL, followsGameTime: true);
            var beforeStart = SensorGeneration(followsGameTime: true);

            ManagerTimeSource.StartSimulation();
            var inSimulation = SensorGeneration(followsGameTime: true);
            Assert.NotEqual(beforeStart, inSimulation);
            Assert.Equal(clock.NowNs, SensorNs(0d, 9_000UL, followsGameTime: true));

            Assert.NotEqual(inSimulation, SensorGeneration(followsGameTime: false));
            Assert.Equal(5_000UL, SensorNs(8d, 5_000UL));
        }

        [Fact]
        public void SensorsKeepTheirEpochWhileTheTimelineStays()
        {
            var system = SensorGeneration(followsGameTime: false);
            SensorNs(1d, 1_000UL);
            Assert.Equal(system, SensorGeneration(followsGameTime: false));

            StartSimulationClock();
            var simulation = SensorGeneration(followsGameTime: true);
            SensorNs(2d, 1_000UL, followsGameTime: true);
            Assert.Equal(simulation, SensorGeneration(followsGameTime: true));
        }

        [Fact]
        public void SensorThatReadsTimeOnlyOnceStillGetsOneDriftWarning()
        {
            const ulong startNs = 1_000_000_000_000UL;
            SensorNs(1d, startNs);

            Assert.Equal(0, WarningsAfterFrame(FoxgloveTimeSource.System, 1.5d, startNs + 2 * HalfSecondNs));
            Assert.Equal(1, WarningsAfterFrame(FoxgloveTimeSource.System, 1.5d, startNs + 2 * HalfSecondNs + 1UL));
            Assert.Contains("behind", Debug.LastWarning);
            Assert.Contains("Time Source", Debug.LastWarning);
            Assert.Equal(0, WarningsAfterFrame(FoxgloveTimeSource.System, 1.5d, startNs + 9 * HalfSecondNs));
        }

        [Fact]
        public void SensorTimeThatRunsAheadGetsTheDriftWarning()
        {
            SensorNs(0d, 1_000UL);

            Assert.Equal(1, WarningsAfterFrame(FoxgloveTimeSource.System, 10d, 1_000_000_000UL));
            Assert.Contains("ahead of", Debug.LastWarning);
        }

        [Fact]
        public void NoDriftWarningWithoutSensorsInSimulationOrDuringPlayback()
        {
            Assert.Equal(0, WarningsAfterFrame(FoxgloveTimeSource.System, 10d, 1_000UL));

            SensorNs(0d, 1_000UL);
            Assert.Equal(0, WarningsAfterFrame(FoxgloveTimeSource.Simulation, 10d, 1_000UL));
            Assert.Equal(0, WarningsAfterFrame(FoxgloveTimeSource.System, 10d, 1_000UL, playbackOwnsTime: true));
        }

        [Fact]
        public void NewPlaySessionStartsANewClock()
        {
            StartSimulationClock();
            Time.timeAsDouble = 3600d;
            Assert.True(ManagerTimeSource.NowNs(FoxgloveTimeSource.Simulation)
                        > FoxgloveTimeUtil.NowUnixTimeNs() + 3_000_000_000_000UL);

            ResetUnityTime();

            AssertCloseToSystemTime(StartSimulationClock().NowNs);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void PublisherCadenceFollowsTheTimeOfTheManager(bool followsGameTime)
        {
            var publisher = new CadencePublisher(new FoxgloveManager { FollowsGameTime = followsGameTime });
            Assert.True(publisher.IsDue());

            Time.unscaledTimeAsDouble = 10d;
            Assert.Equal(!followsGameTime, publisher.IsDue());

            Time.unscaledTimeAsDouble = 20d;
            Time.timeAsDouble = 10d;
            Assert.True(publisher.IsDue());
        }

        [Theory]
        [InlineData(false, 2)]
        [InlineData(true, 1)]
        public void SystemInfoCadenceFollowsTheTimeOfTheManager(bool followsGameTime, int publishesWhileGameTimeStops)
        {
            var manager = new FoxgloveManager { FollowsGameTime = followsGameTime };
            var publisher = new FoxgloveSystemInfoPublisher();
            SetPublisherField(publisher, "_manager", manager);
            RunPublisherMethod(publisher, "OnEnable");
            RunPublisherMethod(publisher, "Update");
            Assert.Equal(1, manager.JsonPublishCalls);

            Time.unscaledTimeAsDouble = 10d;
            RunPublisherMethod(publisher, "Update");
            Assert.Equal(publishesWhileGameTimeStops, manager.JsonPublishCalls);

            Time.unscaledTimeAsDouble = 20d;
            Time.timeAsDouble = 10d;
            RunPublisherMethod(publisher, "Update");
            Assert.Equal(publishesWhileGameTimeStops + 1, manager.JsonPublishCalls);
        }

        [Fact]
        public void PublisherWithoutManagerKeepsUnscaledCadence()
        {
            var publisher = new CadencePublisher(null);
            Assert.True(publisher.IsDue());

            Time.unscaledTimeAsDouble = 10d;
            Assert.True(publisher.IsDue());
        }

        private static IFoxgloveClock StartSimulationClock()
        {
            var clock = ManagerTimeSource.CreatePublishClock(FoxgloveTimeSource.Simulation);
            ManagerTimeSource.StartSimulation();
            return clock;
        }

        private ulong SensorNs(double physicsTimeSeconds, ulong nowNs, bool followsGameTime = false)
            => ManagerTimeSource.GetSensorUnixNs(followsGameTime, physicsTimeSeconds, nowNs, _systemSensorClock);

        private int SensorGeneration(bool followsGameTime)
            => ManagerTimeSource.GetSensorGeneration(followsGameTime, _systemSensorClock);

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

        private static void SetPublisherField(FoxglovePublisherBase publisher, string name, object value)
            => typeof(FoxglovePublisherBase).GetField(name, PublisherMembers).SetValue(publisher, value);

        private static void RunPublisherMethod(FoxglovePublisherBase publisher, string name)
            => publisher.GetType().GetMethod(name, PublisherMembers).Invoke(publisher, null);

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
