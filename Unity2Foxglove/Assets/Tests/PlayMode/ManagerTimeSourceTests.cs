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

            Set(manager, "_playbackStartOffsetSeconds", 100f);
            Set(manager, "_enablePlaybackControl", true);
            typeof(FoxgloveManager).GetMethod("SetupPlaybackControl", NonPublic).Invoke(manager, null);

            var playbackNs = manager.NowNs;
            Assert.That(playbackNs, Is.GreaterThan(beforeNs + 50_000_000_000UL));
            Assert.That(manager.FollowsGameTime, Is.False);
            Assert.That(manager.GetSharedSensorClockUnixTime(Time.fixedTimeAsDouble), Is.EqualTo(playbackNs));
        }

        private FoxgloveManager CreateManager(FoxgloveTimeSource source)
        {
            _managerObject = new GameObject("ManagerTimeSource");
            _managerObject.SetActive(false);
            var manager = _managerObject.AddComponent<FoxgloveManager>();
            Set(manager, "_startOnEnable", false);
            Set(manager, "_timeSource", source);
            _managerObject.SetActive(true);
            return manager;
        }

        private static void Set(FoxgloveManager manager, string field, object value)
            => typeof(FoxgloveManager).GetField(field, NonPublic).SetValue(manager, value);
    }
}
