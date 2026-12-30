// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun
// Purpose: Locks ordinary and generated fanout across selected providers.

using System;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Editor;
using Unity.FoxgloveSDK.SourceGenerators;
using Xunit;
using static Unity.FoxgloveSDK.UnitTests.Terun.TerunTransportProviderTests;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class TerunTransportFanoutTests
    {
        [Fact]
        public void OrdinaryFanoutClassifiesInvalidProviderResultAsFailure()
        {
            var calls = new System.Collections.Generic.List<string>();
            var sessions = new ITerunTransportSession[]
            {
                new OrdinarySession(
                    new TerunTransportId("unity2foxglove.invalid-result"),
                    generation: 187,
                    calls,
                    default(TerunTransportPublishResult))
            };
            var request = new TerunOrdinaryPayloadRequest(
                "ordinary-invalid-result-fixture",
                "/phase187/invalid-result",
                "Demo.Value",
                value: 42,
                logTimeNs: 187,
                sequence: 1,
                TerunDeliveryPolicy.ProviderDefault);

            var result = TerunOrdinaryTransportFanout.Publish(
                sessions,
                in request);

            Assert.Equal(
                new[] { "unity2foxglove.invalid-result" },
                calls);
            Assert.Equal(1, result.Matched);
            Assert.Equal(0, result.Accepted);
            Assert.Equal(0, result.Rejected);
            Assert.Equal(0, result.Unavailable);
            Assert.Equal(1, result.Failed);
            Assert.Equal(
                result.Matched,
                result.Accepted
                + result.Rejected
                + result.Unavailable
                + result.Failed);
            Assert.False(result.AnyAccepted);
            Assert.False(result.AllAccepted);
        }

        [Fact]
        public void GeneratedFanoutUsesExplicitRoutesAndClassifiesEverySelectedProvider()
        {
            var calls = new System.Collections.Generic.List<string>();
            var sessions = new ITerunTransportSession[]
            {
                new GeneratedSession(
                    "unity2foxglove.alpha",
                    calls,
                    TerunTransportPublishResult.Accepted()),
                new GeneratedSession(
                    "unity2foxglove.bravo",
                    calls,
                    TerunTransportPublishResult.Failed("fixture")),
                new GeneratedSession(
                    "unity2foxglove.charlie",
                    calls,
                    TerunTransportPublishResult.Rejected("fixture"))
            };
            var source = new GeneratedSource();
            var request = new TerunGeneratedTransportPublishRequest(
                source,
                topicIndex: 0,
                "/phase186/generated",
                logTimeNs: 186);

            var result = TerunGeneratedTransportFanout.Publish(
                sessions,
                explicitTransportIds: new[]
                {
                    "unity2foxglove.charlie",
                    "unity2foxglove.alpha"
                },
                inheritedTransportIds: new[]
                {
                    new TerunTransportId("unity2foxglove.bravo")
                },
                in request);

            Assert.Equal(
                new[]
                {
                    "unity2foxglove.alpha",
                    "unity2foxglove.charlie"
                },
                calls);
            Assert.Equal(2, result.Matched);
            Assert.Equal(1, result.Accepted);
            Assert.Equal(1, result.Rejected);
            Assert.Equal(0, result.Unavailable);
            Assert.Equal(0, result.Failed);
            Assert.True(result.AnyAccepted);
            Assert.False(result.AllAccepted);
            Assert.Collection(
                result.TargetResults,
                target =>
                {
                    Assert.Equal(
                        new TerunTransportId("unity2foxglove.alpha"),
                        target.TransportId);
                    Assert.Equal(
                        TerunTransportRouteResultState.Accepted,
                        target.State);
                    Assert.Equal(string.Empty, target.Reason);
                },
                target =>
                {
                    Assert.Equal(
                        new TerunTransportId("unity2foxglove.charlie"),
                        target.TransportId);
                    Assert.Equal(
                        TerunTransportRouteResultState.Rejected,
                        target.State);
                    Assert.Equal("fixture", target.Reason);
                });
        }

        [Fact]
        public void GeneratedFanoutSkipsSessionsThatDoNotOwnTheCapturedTopic()
        {
            var calls = new System.Collections.Generic.List<string>();
            var sessions = new ITerunTransportSession[]
            {
                new OwnershipSession(
                    "unity2foxglove.alpha",
                    calls,
                    ownedTopic: "/phase181/other"),
                new OwnershipSession(
                    "unity2foxglove.bravo",
                    calls,
                    ownedTopic: "/phase181/owned")
            };
            var request = new TerunGeneratedTransportPublishRequest(
                new GeneratedSource(),
                topicIndex: 0,
                "/phase181/owned",
                logTimeNs: 181);

            var result = TerunGeneratedTransportFanout.Publish(
                sessions,
                explicitTransportIds: null,
                inheritedTransportIds: new[]
                {
                    new TerunTransportId("unity2foxglove.alpha"),
                    new TerunTransportId("unity2foxglove.bravo")
                },
                in request);

            Assert.Equal(new[] { "unity2foxglove.bravo" }, calls);
            Assert.Equal(1, result.Matched);
            Assert.Equal(1, result.Accepted);
            Assert.Equal(0, result.Rejected + result.Unavailable + result.Failed);
            var target = Assert.Single(result.TargetResults);
            Assert.Equal(
                new TerunTransportId("unity2foxglove.bravo"),
                target.TransportId);

            calls.Clear();
            var unowned = new TerunGeneratedTransportPublishRequest(
                new GeneratedSource(),
                topicIndex: 0,
                "/phase181/unowned",
                logTimeNs: 182);
            var skipped = TerunGeneratedTransportFanout.Publish(
                sessions,
                explicitTransportIds: null,
                inheritedTransportIds: new[]
                {
                    new TerunTransportId("unity2foxglove.alpha"),
                    new TerunTransportId("unity2foxglove.bravo")
                },
                in unowned);

            Assert.Empty(calls);
            Assert.Equal(0, skipped.Matched);
            Assert.False(skipped.AnyAccepted);
            Assert.Empty(skipped.TargetResults);
        }

        [Fact]
        public void GeneratedProviderFailureDiagnosticPreservesTargetReason()
        {
            var calls = new System.Collections.Generic.List<string>();
            var sessions = new ITerunTransportSession[]
            {
                new GeneratedSession(
                    "unity2foxglove.ros2bridge",
                    calls,
                    TerunTransportPublishResult.Rejected(
                        "logical schema mismatch"))
            };
            var request = new TerunGeneratedTransportPublishRequest(
                new GeneratedSource(),
                topicIndex: 0,
                "/phase186/generated",
                logTimeNs: 186);
            var result = TerunGeneratedTransportFanout.Publish(
                sessions,
                explicitTransportIds: new[]
                {
                    "unity2foxglove.ros2bridge"
                },
                inheritedTransportIds: Array.Empty<TerunTransportId>(),
                in request);
            var diagnostic = TerunGeneratedTransportFanout.FormatFailure(
                in result);
            Assert.Contains("1 rejected", diagnostic);
            Assert.Contains(
                "unity2foxglove.ros2bridge: logical schema mismatch",
                diagnostic,
                StringComparison.Ordinal);
        }

        [Fact]
        public void GeneratedFanoutSuppressesOnlyExactRemoteProviderGeneration()
        {
            var calls = new System.Collections.Generic.List<string>();
            var sessions = new ITerunTransportSession[]
            {
                new GeneratedSession(
                    "unity2foxglove.ros2bridge",
                    calls,
                    TerunTransportPublishResult.Accepted(),
                    generation: 17),
                new GeneratedSession(
                    "unity2foxglove.r2fu",
                    calls,
                    TerunTransportPublishResult.Accepted(),
                    generation: 17),
            };
            var request = new TerunGeneratedTransportPublishRequest(
                new GeneratedSource(),
                topicIndex: 0,
                "/phase186/generated-origin",
                logTimeNs: 186);
            var selected = new[]
            {
                "unity2foxglove.ros2bridge",
                "unity2foxglove.r2fu",
            };

            var exact = TerunGeneratedTransportFanout.Publish(
                sessions,
                selected,
                inheritedTransportIds: null,
                in request,
                suppressedTransportId:
                    "unity2foxglove.ros2bridge",
                suppressedGeneration: 17);
            Assert.Equal(
                new[] { "unity2foxglove.r2fu" },
                calls);
            Assert.Equal(1, exact.Matched);
            Assert.Equal(1, exact.Accepted);

            calls.Clear();
            var staleGeneration =
                TerunGeneratedTransportFanout.Publish(
                    sessions,
                    selected,
                    inheritedTransportIds: null,
                    in request,
                    suppressedTransportId:
                        "unity2foxglove.ros2bridge",
                    suppressedGeneration: 16);
            Assert.Equal(selected, calls);
            Assert.Equal(2, staleGeneration.Matched);
            Assert.Equal(2, staleGeneration.Accepted);
        }

        [Fact]
        public void ObservedStatusSeparatesDirectionsAndBoundsDiagnostics()
        {
            var longMessage = new string('x', 700);
            var publish = new TerunTransportDirectionStatus(
                TerunTransportDirection.Publish,
                selected: true,
                TerunTransportObservedState.Ready,
                observedContractCount: 2,
                readyContractCount: 2,
                failedContractCount: 0,
                new TerunTransportDiagnostic(
                    "FOXTRANSPORT101",
                    longMessage));
            var subscribe = new TerunTransportDirectionStatus(
                TerunTransportDirection.Subscribe,
                selected: true,
                TerunTransportObservedState.Failed,
                observedContractCount: 1,
                readyContractCount: 0,
                failedContractCount: 1,
                new TerunTransportDiagnostic(
                    "FOXTRANSPORT102",
                    "decode failed"));
            var diagnostics = Enumerable.Range(
                    0,
                    TerunTransportStatusSnapshot.MaximumDiagnostics + 4)
                .Select(index => new TerunTransportDiagnostic(
                    index == 0
                        ? "FOXTRANSPORT101"
                        : "FOXTRANSPORT" + (200 + index),
                    "diagnostic-" + index))
                .ToArray();

            var snapshot = new TerunTransportStatusSnapshot(
                new TerunTransportId("unity2foxglove.status"),
                generation: 42,
                publish,
                subscribe,
                diagnostics);

            Assert.Equal(TerunTransportObservedState.Degraded, snapshot.State);
            Assert.True(snapshot.Publish.IsReady);
            Assert.False(snapshot.Subscribe.IsReady);
            Assert.Equal(
                TerunTransportStatusSnapshot.MaximumDiagnostics,
                snapshot.Diagnostics.Count);
            Assert.Equal(
                snapshot.Diagnostics.Count,
                snapshot.Diagnostics
                    .Select(diagnostic => diagnostic.Code)
                    .Distinct(StringComparer.Ordinal)
                    .Count());
            Assert.All(
                snapshot.Diagnostics,
                diagnostic => Assert.InRange(
                    diagnostic.Message.Length,
                    1,
                    TerunTransportDiagnostic.MaximumMessageChars));
        }

    }
}
