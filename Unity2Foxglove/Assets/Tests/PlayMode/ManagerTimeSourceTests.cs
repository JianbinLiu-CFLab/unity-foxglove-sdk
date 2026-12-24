// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Assets/Tests/PlayMode
// Purpose: FoxgloveManager time source with real Unity time.

using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Transport;
using UnityEngine;
using UnityEngine.TestTools;

namespace Unity2Foxglove.Tests.PlayMode
{
    /// <summary>Stops Unity game time and compares sensor timestamps with message timestamps.</summary>
    [Category("ManagerTimeSource")]
    public sealed class ManagerTimeSourceTests
    {
        private const BindingFlags NonPublic =
            BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic;

        private GameObject _managerObject;
        private GameObject _lidarObject;

        [SetUp]
        public void StartNewTimeline()
            => typeof(FoxgloveManager).Assembly
                .GetType("Unity.FoxgloveSDK.Components.ManagerTimeSource", throwOnError: true)
                .GetMethod("ResetStaticState", NonPublic)
                .Invoke(null, null);

        [UnityTearDown]
        public IEnumerator RestoreTime()
        {
            Time.timeScale = 1f;
            Object.Destroy(_lidarObject);
            Object.Destroy(_managerObject);
            yield return null;
        }

        [UnityTest]
        public IEnumerator SimulationKeepsOneTimelineAcrossStoppedTimeAndManagers()
        {
            var manager = CreateManager(FoxgloveTimeSource.Simulation);
            yield return null;
            var startNs = manager.NowNs;
            var startSeconds = Time.timeAsDouble;

            Time.timeScale = 0f;
            yield return new WaitForSecondsRealtime(0.7f);
            var stoppedNs = manager.NowNs;
            yield return new WaitForSecondsRealtime(0.1f);
            Assert.That(manager.NowNs, Is.EqualTo(stoppedNs));
            Assert.That(manager.GetSharedSensorClockUnixTime(Time.timeAsDouble), Is.EqualTo(stoppedNs));

            Time.timeScale = 1f;
            Object.Destroy(_managerObject);
            yield return new WaitForSecondsRealtime(0.2f);
            manager = CreateManager(FoxgloveTimeSource.Simulation);
            var elapsedNs = (Time.timeAsDouble - startSeconds) * 1e9;
            Assert.That(manager.NowNs, Is.GreaterThan(stoppedNs));
            Assert.That((double)(manager.NowNs - startNs), Is.EqualTo(elapsedNs).Within(1000d));
        }

        [UnityTest]
        public IEnumerator SystemWarnsWhenASensorThatReadTimeOnceFallsBehind()
        {
            var manager = CreateManager(FoxgloveTimeSource.System);
            manager.GetSharedSensorClockUnixTime(Time.fixedTimeAsDouble);
            LogAssert.Expect(LogType.Warning, new Regex("Sensor timestamps are .* behind .* Time Source"));

            Time.timeScale = 0f;
            yield return new WaitForSecondsRealtime(0.7f);
        }

        [UnityTest]
        public IEnumerator PlaybackControlWithoutReplayHasPriorityOverSimulation()
        {
            var manager = CreateManager(FoxgloveTimeSource.Simulation);
            yield return null;
            Assert.That(manager.FollowsGameTime, Is.True);
            var beforeNs = manager.NowNs;

            EnablePlaybackControl(manager);

            var playbackNs = manager.NowNs;
            Assert.That(playbackNs, Is.GreaterThan(beforeNs + 50_000_000_000UL));
            Assert.That(manager.FollowsGameTime, Is.False);
            Assert.That(manager.GetSharedSensorClockUnixTime(Time.fixedTimeAsDouble), Is.EqualTo(playbackNs));
        }

        [UnityTest]
        public IEnumerator LidarThatStartsBeforeTheManagerFollowsEveryChangeOfTheTimeline()
        {
            var manager = CreateManager(FoxgloveTimeSource.Simulation, enabled: false);
            _lidarObject = new GameObject("ManagerTimeSourceLidar");
            var lidar = _lidarObject.AddComponent<VirtualLidar>();
            Set(lidar, "_manager", manager);

            Time.timeScale = 0f;
            yield return null; // The LiDAR reads the time in Start.
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.That(LidarNs(lidar), Is.LessThan(manager.NowNs - 200_000_000UL));

            manager.enabled = true;
            yield return null;
            Time.timeScale = 1f;
            yield return new WaitForFixedUpdate();
            AssertLidarSharesTheSensorTime(lidar, manager);

            EnablePlaybackControl(manager);
            yield return new WaitForFixedUpdate();
            AssertLidarSharesTheSensorTime(lidar, manager);
        }

        private static void AssertLidarSharesTheSensorTime(VirtualLidar lidar, FoxgloveManager manager)
            => Assert.That(
                (double)LidarNs(lidar) - manager.GetSharedSensorClockUnixTime(Time.fixedTimeAsDouble),
                Is.EqualTo(0d).Within(1000d));

        private static ulong LidarNs(VirtualLidar lidar)
        {
            var clock = typeof(VirtualLidar).GetField("_scanClock", NonPublic).GetValue(lidar);
            return (ulong)clock.GetType().GetMethod("GetScanStartUnixNs")
                .Invoke(clock, new object[] { Time.fixedTimeAsDouble });
        }

        private static void EnablePlaybackControl(FoxgloveManager manager)
        {
            Set(manager, "_playbackStartOffsetSeconds", 100f);
            Set(manager, "_enablePlaybackControl", true);
            typeof(FoxgloveManager).GetMethod("SetupPlaybackControl", NonPublic).Invoke(manager, null);
        }

        private FoxgloveManager CreateManager(FoxgloveTimeSource source, bool enabled = true)
        {
            _managerObject = new GameObject("ManagerTimeSource");
            _managerObject.SetActive(false);
            var manager = _managerObject.AddComponent<FoxgloveManager>();
            Set(manager, "_startOnEnable", false);
            Set(manager, "_timeSource", source);
            manager.enabled = enabled;
            _managerObject.SetActive(true);
            return manager;
        }

        private static void Set(MonoBehaviour component, string field, object value)
            => component.GetType().GetField(field, NonPublic).SetValue(component, value);
    }
}
