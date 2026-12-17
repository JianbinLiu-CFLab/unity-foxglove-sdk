// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Phase", "173-030")]
    [Trait("Domain", "Publishing")]
    public sealed class PublisherBaseReviewTests
    {
        [Fact]
        public void PublisherBaseUsesUnitySafeManagerAccessAndReResolution()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var generic = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisher.cs");
            var currentLogTime = SourceProperty(source, "protected ulong CurrentLogTimeNs");
            var ensureManager = SourceMethod(source, "protected bool EnsureManagerAvailable");

            Assert.Contains("if (_manager == null)", currentLogTime, StringComparison.Ordinal);
            Assert.DoesNotContain("_manager?.NowNs", currentLogTime, StringComparison.Ordinal);
            Assert.Contains("_managerWasResolved", ensureManager, StringComparison.Ordinal);
            Assert.Contains("_nextManagerResolveTime", ensureManager, StringComparison.Ordinal);
            Assert.Contains("ResolveManager();", ensureManager, StringComparison.Ordinal);
            Assert.Contains("if (!EnsureManagerAvailable()) return;", generic, StringComparison.Ordinal);
        }

        [Fact]
        public void SpecializedPublishersUseBaseManagerReResolutionGuard()
        {
            var protobuf = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/ProtobufPublisher.cs");
            var sceneCube = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Runtime/Schemas/Proto/Publishers/FoxgloveSceneCubePublisher.cs");
            var protobufUpdate = SourceMethod(protobuf, "protected virtual void Update()");
            var sceneCubeUpdate = SourceMethod(sceneCube, "protected override void Update()");

            Assert.Contains("if (!EnsureManagerAvailable()) return;", protobufUpdate, StringComparison.Ordinal);
            Assert.Contains("if (!EnsureManagerAvailable()) return;", sceneCubeUpdate, StringComparison.Ordinal);
            Assert.DoesNotContain("if (_manager == null) return;", protobufUpdate, StringComparison.Ordinal);
            Assert.DoesNotContain("if (_manager == null) return;", sceneCubeUpdate, StringComparison.Ordinal);
        }

        [Fact]
        public void PublisherBaseCentralizesPublishToggleAndCachesInspectorSummaries()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var shouldPublish = SourceMethod(source, "protected bool ShouldPublishNow");
            var shouldPublishFixed = SourceMethod(source, "protected bool ShouldPublishNowFixed");

            Assert.Contains("if (!_publishOnEnable || IsReplaySuppressed)", shouldPublish, StringComparison.Ordinal);
            Assert.Contains("if (!_publishOnEnable || IsReplaySuppressed)", shouldPublishFixed, StringComparison.Ordinal);
            Assert.Contains("get { return _supportedEncodingSummaryCache ??= BuildSupportedEncodingSummary(); }", source, StringComparison.Ordinal);
            Assert.Contains("InvalidateSupportedEncodingSummaryCache();", source, StringComparison.Ordinal);
            Assert.Contains("cache the value locally before", source, StringComparison.Ordinal);
        }

        [Fact]
        public void PublisherBaseUsesEffectiveReplaySuppressionForEveryOutputPath()
        {
            var source = TestSources.Text(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var guardedMethods = new[]
            {
                "private bool ShouldPreparePublishPayload(",
                "protected bool ShouldPrepareOrdinaryTransportPayload()",
                "protected void Publish(object message, ulong logTimeNs, PublisherEncodingResolution resolution)",
                "protected void PublishProto(byte[] payload, ulong logTimeNs, PublisherEncodingResolution resolution)",
                "protected void PublishMsgPack(byte[] payload, ulong logTimeNs, PublisherEncodingResolution resolution)",
                "protected FoxRunOrdinaryTransportFanoutResult PublishOrdinaryTransport("
            };

            foreach (var signature in guardedMethods)
            {
                var method = SourceMethod(source, signature);
                Assert.Contains("IsReplaySuppressed", method, StringComparison.Ordinal);
                Assert.DoesNotContain("_replaySuppressed", method, StringComparison.Ordinal);
            }
        }

        private static string SourceMethod(string source, string signature)
            => Unity.FoxgloveSDK.Tests.PhaseValidationSourceHelpers.SourceMethod(source, signature);

        private static string SourceProperty(string source, string signature)
            => Unity.FoxgloveSDK.Tests.PhaseValidationSourceHelpers.SourceProperty(source, signature);
    }
}
