// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Terun hub cadence per time source, and source discovery while game time stops.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections;
using System.Reflection;
using Terun;
using Unity.FoxgloveSDK.Components;
using UnityEngine;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    /// <summary>Drives the production hub with separate system and game time.</summary>
    public sealed class FoxgloveLogHubTimeSourceTests : IDisposable
    {
        private const BindingFlags InstanceFlags = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo InstanceField =
            typeof(FoxgloveLogHub).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic);

        private readonly FoxgloveLogHub _hub = new FoxgloveLogHub();

        public FoxgloveLogHubTimeSourceTests()
        {
            ResetHubTime();
            InstanceField.SetValue(null, _hub);
            SetHubMember("_enableFallbackSceneScan", false);
        }

        public void Dispose()
        {
            typeof(FoxgloveLogHub).GetMethod("OnDestroy", InstanceFlags).Invoke(_hub, null);
            UnityEngine.Object.ResetForTests();
            ResetHubTime();
        }

        [Theory]
        [InlineData(false, 4)]
        [InlineData(true, 2)]
        public void FixedRateFollowsTheTimeOfTheManager(bool followsGameTime, int expectedPublishes)
        {
            UseHubManager(followsGameTime);
            var topic = AddOneHertzTopic();

            for (var second = 0; second < 4; second++)
                RunHubFrame(systemSeconds: second, gameSeconds: second * 0.5d);

            Assert.Equal(expectedPublishes, topic.Evaluations);
        }

        [Fact]
        public void SimulationStopsFixedRateWhileGameTimeStopsAndResumesWithoutABurst()
        {
            UseHubManager(followsGameTime: true);
            var topic = AddOneHertzTopic();
            RunHubFrame(0d, 5d);

            for (var second = 1; second <= 10; second++)
                RunHubFrame(second, 5d);
            Assert.Equal(1, topic.Evaluations);

            RunHubFrame(11d, 6d);
            RunHubFrame(11.1d, 6.1d);
            Assert.Equal(2, topic.Evaluations);
        }

        [Fact]
        public void FixedRateContinuesWhenASimulationManagerAppearsLater()
        {
            var topic = AddOneHertzTopic();
            RunHubFrame(systemSeconds: 5_000d, gameSeconds: 3d);
            Assert.Equal(1, topic.Evaluations);

            UseHubManager(followsGameTime: true);
            RunHubFrame(5_001d, 4d);

            Assert.Equal(2, topic.Evaluations);
        }

        [Fact]
        public void SceneScanFindsSourcesWhileGameTimeStops()
        {
            UseHubManager(followsGameTime: false);
            SetHubMember("_enableFallbackSceneScan", true);
            SetHubMember("_scanTimer", 2f);
            Time.deltaTime = 0f;
            Time.unscaledDeltaTime = 1.5f;
            var topic = new OneHertzTopic();
            UnityEngine.Object.RegisterForTests(topic);

            RunHubFrame(0d, 0d);
            Assert.False(RegisteredSources.Contains(topic));
            RunHubFrame(1.5d, 0d);
            Assert.True(RegisteredSources.Contains(topic));
        }

        private IDictionary RegisteredSources => (IDictionary)HubMember("_sources").GetValue(_hub);

        private void UseHubManager(bool followsGameTime)
            => SetHubMember("_manager", new FoxgloveManager { FollowsGameTime = followsGameTime });

        private OneHertzTopic AddOneHertzTopic()
        {
            var topic = new OneHertzTopic { isActiveAndEnabled = true };
            Assert.True((bool)typeof(FoxgloveLogHub)
                .GetMethod("AddSourceNow", InstanceFlags)
                .Invoke(_hub, new object[] { topic }));
            return topic;
        }

        private void RunHubFrame(double systemSeconds, double gameSeconds)
        {
            Time.realtimeSinceStartupAsDouble = systemSeconds;
            Time.timeAsDouble = gameSeconds;
            typeof(FoxgloveLogHub).GetMethod("Update", InstanceFlags).Invoke(_hub, null);
        }

        private static void ResetHubTime()
        {
            Time.realtimeSinceStartupAsDouble = 0d;
            Time.timeAsDouble = 0d;
            Time.deltaTime = 0f;
            Time.unscaledDeltaTime = 0f;
        }

        private static FieldInfo HubMember(string name)
        {
            var field = typeof(FoxgloveLogHub).GetField(name, InstanceFlags);
            Assert.NotNull(field);
            return field;
        }

        private void SetHubMember(string name, object value) => HubMember(name).SetValue(_hub, value);

        /// <summary>Counts how often the hub finds the 1 Hz topic due.</summary>
        private sealed class OneHertzTopic : MonoBehaviour, IFoxgloveLogSource, IFoxgloveLogPolicySource
        {
            internal int Evaluations { get; private set; }

            public int FoxgloveLog_TopicCount => 1;

            public FoxgloveLogTopicInfo FoxgloveLog_GetTopic(int index)
                => new FoxgloveLogTopicInfo(
                    "/time-source/one-hertz",
                    1f,
                    TerunPolicy.FixedRate,
                    0f,
                    TerunFlow.Publish,
                    publishTransportIds: null,
                    subscribeTransportId: null,
                    declaredEncoding: (TerunEncoding)0,
                    hasExplicitEncoding: false,
                    deliveryPolicy: TerunDeliveryPolicy.ProviderDefault,
                    hasExplicitDeliveryPolicy: false,
                    hasExplicitHz: true);

            public void FoxgloveLog_Publish(int topicIndex, FoxgloveManager manager, ulong nowNs) { }

            public bool FoxgloveLog_ShouldPublish(int topicIndex, double nowSeconds)
            {
                Evaluations++;
                return true;
            }

            public void FoxgloveLog_MarkPublished(int topicIndex, double nowSeconds) { }
        }
    }
}
#endif
