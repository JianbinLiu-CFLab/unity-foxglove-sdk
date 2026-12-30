// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Terun/Transport
// Purpose: Verifies how the transport coordinator shares one capture between outputs.

using System;
using System.Collections.Generic;
using Terun;
using Unity.FoxgloveSDK.Components;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Terun
{
    public sealed class TerunTransportCoordinatorTests
    {
        private const string Topic = "/group";

        [Fact]
        public void OutputsShareOneCaptureAndAStoppedOutputDoesNotStopTheOther()
        {
            var source = new CaptureSource();
            var first = new GeneratedOutput("test.first");
            var second = new GeneratedOutput("test.second");
            var coordinator = new TerunTransportCoordinator();
            using var snapshot = Freeze(1, first, second);
            coordinator.SetSession(snapshot);

            for (var i = 0; i < 3; i++)
            {
                source.Value = 10 + i;
                if (i == 2)
                    first.Dispose();
                var result = coordinator.PublishGenerated(source, 0, Topic, null, 888UL + (ulong)i);
                Assert.Equal(i == 2 ? 1 : 2, result.Accepted);
                Assert.Equal(i == 2 ? 1 : 0, result.Unavailable);
            }

            Assert.Equal(new[] { (Topic, 10, 888UL, 0UL), (Topic, 11, 889UL, 1UL) }, first.Samples);
            Assert.Equal(
                new[] { (Topic, 10, 888UL, 0UL), (Topic, 11, 889UL, 1UL), (Topic, 12, 890UL, 2UL) },
                second.Samples);
            Assert.Equal(3, source.SequenceReads);
        }

        [Fact]
        public void SequenceCountsPerTopicAndRestartsWithTheSession()
        {
            var source = new CaptureSource();
            var coordinator = new TerunTransportCoordinator();
            for (ulong generation = 1; generation <= 2; generation++)
            {
                var output = new GeneratedOutput("test.output", generation);
                using (var snapshot = Freeze(generation, output))
                {
                    coordinator.SetSession(snapshot);
                    Assert.True(coordinator.PublishGenerated(source, 0, Topic, null, 123).AllAccepted);
                    Assert.True(coordinator.PublishGenerated(source, 0, Topic, new[] { output.Id.Value }, 124).AllAccepted);
                    Assert.True(coordinator.PublishGenerated(source, 0, "/other", null, 125).AllAccepted);
                    source.Sequence = 72;
                    Assert.True(coordinator.PublishGenerated(source, 0, Topic, null, 126).AllAccepted);
                    source.Sequence = 0;
                    Assert.Equal(0, coordinator.PublishGenerated(
                        source, 0, Topic, new[] { FoxgloveWebSocketTransport.Id }, 127).Matched);
                    Assert.Equal(0, coordinator.PublishGenerated(
                        source, 0, Topic, null, 128, output.Id.Value, generation).Matched);
                }

                Assert.Equal(1, coordinator.PublishGenerated(source, 0, Topic, null, 129).Unavailable);
                coordinator.ClearSession();
                Assert.Equal(0, coordinator.PublishGenerated(source, 0, Topic, null, 130).Matched);
                Assert.Equal(
                    new[] { (Topic, 0, 123UL, 0UL), (Topic, 0, 124UL, 1UL), ("/other", 0, 125UL, 0UL), (Topic, 0, 126UL, 72UL) },
                    output.Samples);
            }
        }

        [Fact]
        public void OutputCapturedForOneTopicDoesNotReceiveInheritedTopics()
        {
            var source = new CaptureSource();
            var output = new GeneratedOutput("test.output");
            var coordinator = new TerunTransportCoordinator();
            using var snapshot = Freeze(1, output);
            coordinator.SetSession(snapshot, new[] { FoxgloveWebSocketTransport.TransportId });

            Assert.Equal(0, coordinator.PublishGenerated(source, 0, Topic, null, 100).Matched);
            Assert.Empty(output.Samples);
            Assert.True(coordinator.PublishGenerated(source, 0, Topic, new[] { output.Id.Value }, 101).AllAccepted);
            Assert.Single(output.Samples);

            source.FailSequence = true;
            Assert.Equal(1, coordinator.PublishGenerated(source, 0, Topic, new[] { output.Id.Value }, 102).Failed);
            Assert.Single(output.Samples);
        }

        [Fact]
        public void TopicWithoutAnOutputAllocatesNothingAndReadsNoSequence()
        {
            var source = new CaptureSource();
            var output = new GeneratedOutput("test.output");
            var coordinator = new TerunTransportCoordinator();
            using var snapshot = Freeze(1, output);
            coordinator.SetSession(snapshot, new[] { FoxgloveWebSocketTransport.TransportId });
            Assert.Equal(0, coordinator.PublishGenerated(source, 0, Topic, null, 100).Matched);

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 64; i++)
                coordinator.PublishGenerated(source, 0, Topic, null, 101UL + (ulong)i);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.Equal(0L, allocated);
            Assert.Equal(0, source.SequenceReads);
            Assert.Empty(output.Samples);
        }

        [Fact]
        public void OrdinarySelectionNamesExactlyTheOutputsThatReceiveThePayload()
        {
            var first = new OrdinaryOutput("test.first", typeof(double));
            var second = new OrdinaryOutput("test.second", typeof(double));
            var coordinator = new TerunTransportCoordinator();
            var request = new TerunOrdinaryPayloadRequest(
                "speed", "/robot/speed", typeof(double).FullName, 2.5d, 200, 3, TerunDeliveryPolicy.ProviderDefault);
            using var snapshot = Freeze(1, first, second);
            foreach (var inherited in new[]
                     {
                         new[] { FoxgloveWebSocketTransport.TransportId },
                         new[] { second.Id },
                         new[] { first.Id, second.Id }
                     })
            {
                first.Received.Clear();
                second.Received.Clear();
                coordinator.SetSession(snapshot, inherited);

                var result = coordinator.PublishOrdinary(in request);

                Assert.Equal(coordinator.SelectsOrdinary(first.Id) ? 1 : 0, first.Received.Count);
                Assert.Equal(coordinator.SelectsOrdinary(second.Id) ? 1 : 0, second.Received.Count);
                Assert.Equal(Array.IndexOf(inherited, first.Id) >= 0 ? 1 : 0, first.Received.Count);
                Assert.Equal(Array.IndexOf(inherited, second.Id) >= 0 ? 1 : 0, second.Received.Count);
                Assert.Equal(first.Received.Count + second.Received.Count, result.Accepted);
            }
        }

        [Fact]
        public void DemandAsksOnlySelectedOutputs()
        {
            var selected = new OrdinaryOutput("test.selected", typeof(int));
            var other = new OrdinaryOutput("test.other", typeof(double));
            var coordinator = new TerunTransportCoordinator();
            using var snapshot = Freeze(1, selected, other);

            coordinator.SetSession(snapshot, Array.Empty<TerunTransportId>());
            Assert.False(TerunOrdinaryTransportFanout.HasDemand(snapshot, typeof(int)));
            Assert.Empty(selected.Asked);

            coordinator.SetSession(snapshot, new[] { selected.Id });
            Assert.True(TerunOrdinaryTransportFanout.HasDemand(snapshot, typeof(int)));
            Assert.False(TerunOrdinaryTransportFanout.HasDemand(snapshot, typeof(double)));
            Assert.Equal(new[] { typeof(int), typeof(double) }, selected.Asked);
            Assert.Empty(other.Asked);
        }

        private static TerunTransportSessionSnapshot Freeze(ulong generation, params ITerunTransportSession[] sessions)
            => new TerunTransportSessionSnapshot(generation, sessions, null, sessions);

        private sealed class CaptureSource : ITerunGeneratedTransportSource
        {
            private readonly ITerunGeneratedMemberAccess _member;

            internal CaptureSource()
                => _member = new TerunGeneratedMemberAccess<int>(
                    "value", Topic, string.Empty, TerunFlow.Publish, null, null,
                    TerunEncoding.JSON, TerunDeliveryPolicy.ProviderDefault, () => Value);

            internal int Value { get; set; }
            internal ulong Sequence { get; set; }
            internal bool FailSequence { get; set; }
            internal int SequenceReads { get; private set; }
            public int TerunTransport_MemberCount => 1;
            public ITerunGeneratedMemberAccess TerunTransport_GetMember(int index) => _member;

            public ulong TerunTransport_GetCaptureSequence(int topicIndex)
            {
                SequenceReads++;
                return FailSequence ? throw new InvalidOperationException("Sequence unavailable.") : Sequence;
            }
        }

        private sealed class GeneratedOutput : ITerunTransportSession, ITerunGeneratedTransportSession
        {
            private bool _stopped;

            internal GeneratedOutput(string id, ulong generation = 1)
            {
                Id = new TerunTransportId(id);
                Generation = generation;
            }

            internal List<(string topic, int value, ulong time, ulong sequence)> Samples { get; } =
                new List<(string, int, ulong, ulong)>();
            public TerunTransportId Id { get; }
            public ulong Generation { get; }
            public TerunTransportCapabilities Capabilities => TerunTransportCapabilities.Publish;

            public TerunTransportPublishResult PublishGenerated(in TerunGeneratedTransportPublishRequest request)
            {
                if (_stopped)
                    return TerunTransportPublishResult.Unavailable("stopped");
                Samples.Add((request.Topic, (int)request.Source.TerunTransport_GetMember(0).ReadBoxed(),
                    request.LogTimeNs, request.CaptureSequence));
                return TerunTransportPublishResult.Accepted();
            }

            public TerunTransportPublishResult Publish(in TerunTransportPublishRoute route)
                => throw new NotSupportedException();

            public TerunTransportSubscribeResult Subscribe(in TerunTransportSubscribeRoute route)
                => throw new NotSupportedException();

            public void Dispose() => _stopped = true;
        }

        private sealed class OrdinaryOutput : ITerunTransportSession, ITerunOrdinaryValueSession
        {
            private readonly Type _wanted;

            internal OrdinaryOutput(string id, Type wanted)
            {
                Id = new TerunTransportId(id);
                _wanted = wanted;
            }

            internal List<Type> Asked { get; } = new List<Type>();
            internal List<object> Received { get; } = new List<object>();
            public TerunTransportId Id { get; }
            public ulong Generation => 1;
            public TerunTransportCapabilities Capabilities => TerunTransportCapabilities.Publish;
            public string StableMapperId => Id.Value;

            public bool HasOrdinaryDemand(Type valueType)
            {
                Asked.Add(valueType);
                return valueType == _wanted;
            }

            public bool TryPublishOrdinaryValue(
                in TerunOrdinaryPayloadRequest request, out TerunTransportPublishResult result)
            {
                Received.Add(request.Value);
                result = TerunTransportPublishResult.Accepted();
                return true;
            }

            public bool TryMap(in TerunOrdinaryPayloadRequest request,
                out TerunOrdinaryPayloadContribution contribution, out string reason)
                => throw new NotSupportedException();

            public TerunTransportPublishResult Publish(in TerunTransportPublishRoute route)
                => throw new NotSupportedException();

            public TerunTransportSubscribeResult Subscribe(in TerunTransportSubscribeRoute route)
                => throw new NotSupportedException();

            public void Dispose()
            {
            }
        }
    }
}
