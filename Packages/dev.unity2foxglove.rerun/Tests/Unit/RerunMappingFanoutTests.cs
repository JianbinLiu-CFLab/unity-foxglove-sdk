// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Tests/Unit
// Purpose: Verifies generation, selection and per-member dispatch with real transport sessions.

using System;
using System.Collections.Generic;
using System.IO;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Unity.FoxgloveSDK.Components;
using Unity.RerunSDK.IO.Rrd;
using Unity2Foxglove.Ros2Bridge.Schemas.Ros2Msg;
using Xunit;
using RerunLogMsg = Rerun.LogMsg.V1Alpha1;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingFanoutTests
    {
        private const string Topic = "/group";

        [Fact]
        public void ScalarSequenceFollowsCapturesAndRestartsWithTheGeneration()
        {
            var coordinator = new FoxRunTransportCoordinator();
            var source = new Accessors();
            var reads = 0;
            source.Members.Add(Member("metric", () => ++reads));
            for (ulong generation = 1; generation <= 2; generation++)
            {
                var session = NewOutput(generation);
                try
                {
                    var sessions = new IFoxRunTransportSession[] { session };
                    using (var snapshot = new FoxRunTransportSessionSnapshot(generation, sessions, null, sessions))
                    {
                        coordinator.SetSession(snapshot);
                        Assert.True(coordinator.PublishGenerated(source, 0, Topic, null, 123).AllAccepted);
                        Assert.True(coordinator.PublishGenerated(source, 0, Topic, new[] { session.Id.Value }, 124).AllAccepted);
                        source.Sequence = 72;
                        Assert.True(coordinator.PublishGenerated(source, 0, Topic, null, 125).AllAccepted);
                        source.Sequence = 0;
                        Assert.Equal(0, coordinator.PublishGenerated(source, 0, Topic,
                            new[] { FoxgloveWebSocketTransport.Id }, 126).Matched);
                        Assert.Equal(0, coordinator.PublishGenerated(source, 0, Topic,
                            null, 127, session.Id.Value, generation).Matched);
                    }
                    Assert.Equal(1, coordinator.PublishGenerated(source, 0, Topic, null, 128).Unavailable);
                    coordinator.ClearSession();
                    Assert.Equal(0, coordinator.PublishGenerated(source, 0, Topic, null, 129).Matched);
                    Assert.Equal(3 * (int)generation, reads);
                    Assert.Equal(3, session.Diagnostics.Written);
                    var rows = DecodeScalars(session.RecordingPath);
                    Assert.Equal(new long[] { 0, 1, 72 }, rows.ConvertAll(row => row.tick));
                    Assert.Equal(new long[] { 123, 124, 125 }, rows.ConvertAll(row => row.time));
                }
                finally
                {
                    session.Dispose();
                    File.Delete(session.RecordingPath);
                }
            }
        }

        [Fact]
        public void InheritedListDoesNotIncludeProvidersCapturedForOtherTopics()
        {
            var source = new Accessors();
            source.Members.Add(Member("int32", () => 123));
            var ros = new Int32BridgeSession();
            var coordinator = new FoxRunTransportCoordinator();
            var sessions = new IFoxRunTransportSession[] { ros };
            using var snapshot = new FoxRunTransportSessionSnapshot(1, sessions, null, sessions);
            coordinator.SetSession(snapshot, new[] { FoxgloveWebSocketTransport.TransportId });
            Assert.Equal(0, coordinator.PublishGenerated(source, 0, Topic, null, 100).Matched);
            Assert.Empty(ros.Samples);
            Assert.Equal(0, source.SequenceReads);
            Assert.True(coordinator.PublishGenerated(source, 0, Topic, new[] { ros.Id.Value }, 101).AllAccepted);
            Assert.Single(ros.Samples);
            Assert.Equal(1, source.SequenceReads);
            source.FailSequence = true;
            Assert.Equal(1, coordinator.PublishGenerated(source, 0, Topic, new[] { ros.Id.Value }, 102).Failed);
            Assert.Single(ros.Samples);
        }

        [Fact]
        public void UnmatchedGeneratedPublishDoesNotAllocateOrReadTheCaptureSequence()
        {
            var source = new Accessors();
            source.Members.Add(Member("int32", () => 123));
            var ros = new Int32BridgeSession();
            var coordinator = new FoxRunTransportCoordinator();
            var sessions = new IFoxRunTransportSession[] { ros };
            using var snapshot = new FoxRunTransportSessionSnapshot(1, sessions, null, sessions);
            coordinator.SetSession(snapshot, new[] { FoxgloveWebSocketTransport.TransportId });
            Assert.Equal(0, coordinator.PublishGenerated(source, 0, Topic, null, 100).Matched);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 64; i++)
                coordinator.PublishGenerated(source, 0, Topic, null, 101UL + (ulong)i);
            Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
            Assert.Equal(0, source.SequenceReads);
            Assert.Empty(ros.Samples);
        }

        [Fact]
        public void OrdinaryDemandSelectionMatchesOrdinaryFanoutRouting()
        {
            var session = NewOutput(1);
            try
            {
                var coordinator = new FoxRunTransportCoordinator();
                var sessions = new IFoxRunTransportSession[] { session };
                var request = new FoxRunOrdinaryPayloadRequest(
                    "speed", "/robot/speed", typeof(double).FullName, 2.5d, 200, 3,
                    FoxRunDeliveryPolicy.ProviderDefault);
                using var snapshot = new FoxRunTransportSessionSnapshot(1, sessions, null, sessions);
                foreach (var inherited in new[]
                         {
                             new[] { FoxgloveWebSocketTransport.TransportId },
                             new[] { session.Id },
                         })
                {
                    coordinator.SetSession(snapshot, inherited);
                    var selected = coordinator.SelectsOrdinary(session.Id);
                    var result = coordinator.PublishOrdinary(in request);
                    Assert.Equal(inherited[0] == session.Id, selected);
                    Assert.Equal(selected ? 1 : 0, result.Matched);
                    Assert.Equal(selected ? 1 : 0, result.Accepted);
                }
                coordinator.ClearSession();
                session.Dispose();
                Assert.Single(DecodeScalars(session.RecordingPath));
            }
            finally
            {
                session.Dispose();
                File.Delete(session.RecordingPath);
            }
        }

        [Fact]
        public void CdrAndRrdShareCaptureEvenWhenOneOutputStops()
        {
            var source = new Accessors();
            var reads = 0;
            var snapshotValue = 0;
            source.Members.Add(Member("int32", () => snapshotValue));
            var session = NewOutput(1);
            var ros = new Int32BridgeSession();
            try
            {
                var coordinator = new FoxRunTransportCoordinator();
                var sessions = new IFoxRunTransportSession[] { session, ros };
                using (var snapshot = new FoxRunTransportSessionSnapshot(1, sessions, null, sessions))
                {
                    coordinator.SetSession(snapshot);
                    for (var i = 0; i < 3; i++)
                    {
                        snapshotValue = ++reads;
                        if (i == 2)
                            session.Dispose();
                        var result = coordinator.PublishGenerated(source, 0, Topic, null, 888UL + (ulong)i);
                        Assert.Equal(i == 2 ? 1 : 2, result.Accepted);
                        Assert.Equal(i == 2 ? 1 : 0, result.Unavailable);
                    }
                }
                var rows = DecodeScalars(session.RecordingPath);
                Assert.Equal(2, rows.Count);
                Assert.Equal(3, ros.Samples.Count);
                Assert.Equal(3, source.SequenceReads);
                for (var i = 0; i < 3; i++)
                {
                    var sample = ros.Samples[i];
                    var reader = new Ros2CdrReader(sample.bytes);
                    var value = reader.ReadInt32();
                    reader.EnsureFullyConsumed();
                    Assert.Equal(i + 1, value);
                    Assert.Equal(888UL + (ulong)i, sample.time);
                    Assert.Equal((ulong)i, sample.sequence);
                    if (i < 2)
                    {
                        Assert.Equal(value, rows[i].value);
                        Assert.Equal((long)sample.time, rows[i].time);
                        Assert.Equal((long)sample.sequence, rows[i].tick);
                    }
                }
            }
            finally
            {
                session.Dispose();
                File.Delete(session.RecordingPath);
            }
        }

        private sealed class Int32BridgeSession : IFoxRunTransportSession, IFoxRunGeneratedTransportSession
        {
            internal readonly List<(byte[] bytes, ulong time, ulong sequence)> Samples =
                new List<(byte[], ulong, ulong)>();
            public FoxRunTransportId Id => new FoxRunTransportId("unity2foxglove.ros2bridge");
            public FoxRunTransportCapabilities Capabilities => FoxRunTransportCapabilities.Publish;
            public ulong Generation => 1;

            public FoxRunTransportPublishResult PublishGenerated(in FoxRunGeneratedTransportPublishRequest request)
            {
                var writer = new Ros2CdrWriter(8, 8);
                writer.WriteInt32((int)request.Source.FoxRunTransport_GetMember(0).ReadBoxed());
                Samples.Add((writer.ToArray(), request.LogTimeNs, request.CaptureSequence));
                return FoxRunTransportPublishResult.Accepted();
            }

            public FoxRunTransportPublishResult Publish(in FoxRunTransportPublishRoute route)
                => throw new NotSupportedException();

            public FoxRunTransportSubscribeResult Subscribe(in FoxRunTransportSubscribeRoute route)
                => throw new NotSupportedException();

            void IDisposable.Dispose() { }
        }

        [Fact]
        public void UnsupportedGroupedMemberDoesNotDiscardHealthySiblings()
        {
            var source = new Accessors { Sequence = 77 };
            source.Members.Add(Member("first", () => 12));
            source.Members.Add(Member("unsupported", () => new object()));
            source.Members.Add(Member("Probe\nfield\nlast\n/group\n1\nlast", () => 34));
            var session = NewOutput(5);
            try
            {
                var result = session.PublishGenerated(new FoxRunGeneratedTransportPublishRequest(source, 0, Topic, 188));
                Assert.Equal(FoxRunTransportRouteResultState.Rejected, result.State);
                Assert.Contains("unsupported", result.Reason);
                session.Dispose();
                var rows = DecodeScalars(session.RecordingPath);
                Assert.Equal(2, rows.Count);
                Assert.Equal(("telemetry/group/__foxrun_grouped/first", 12d, 77L, 188L), rows[0]);
                Assert.Equal(("telemetry/group/__foxrun_grouped/last", 34d, 77L, 188L), rows[1]);
            }
            finally
            {
                session.Dispose();
                File.Delete(session.RecordingPath);
            }
        }

        [Fact]
        public void InvalidGroupedMemberPathDoesNotDiscardHealthySiblings()
        {
            var source = new Accessors { Sequence = 78 };
            source.Members.Add(Member("first", () => 12));
            source.Members.Add(Member("bad/field", () => 56));
            source.Members.Add(Member("last", () => 34));
            var session = NewOutput(6);
            try
            {
                var result = session.PublishGenerated(new FoxRunGeneratedTransportPublishRequest(source, 0, Topic, 189));
                Assert.Equal(FoxRunTransportRouteResultState.Rejected, result.State);
                Assert.Contains("bad/field", result.Reason);
                session.Dispose();
                var rows = DecodeScalars(session.RecordingPath);
                Assert.Equal(2, rows.Count);
                Assert.Equal(("telemetry/group/__foxrun_grouped/first", 12d, 78L, 189L), rows[0]);
                Assert.Equal(("telemetry/group/__foxrun_grouped/last", 34d, 78L, 189L), rows[1]);
            }
            finally
            {
                session.Dispose();
                File.Delete(session.RecordingPath);
            }
        }

        private static RerunTransportSession NewOutput(ulong generation)
            => new RerunTransportSession(generation, "dispatch",
                Path.Combine(Path.GetTempPath(), "fanout.rrd"), 16, 1, 5000);

        private static FoxRunGeneratedMemberAccess<T> Member<T>(string id, Func<T> read)
            => new FoxRunGeneratedMemberAccess<T>(id, Topic, string.Empty, FoxRunFlow.Publish, null, null,
                FoxRunEncoding.JSON, FoxRunDeliveryPolicy.ProviderDefault, read);

        private static List<(string entity, double value, long tick, long time)> DecodeScalars(string path)
        {
            var rows = new List<(string, double, long, long)>();
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            stream.Position = RrdConstants.StreamHeaderSize;
            while (stream.Position < stream.Length)
            {
                var kind = reader.ReadUInt64();
                var length = checked((int)reader.ReadUInt64());
                if (kind == RrdConstants.MsgKindEnd)
                    break;
                var bytes = reader.ReadBytes(length);
                if (kind != RrdConstants.MsgKindArrowMsg)
                    continue;
                var message = RerunLogMsg.ArrowMsg.Parser.ParseFrom(bytes);
                using var ipc = new ArrowStreamReader(new MemoryStream(message.Payload.ToByteArray()));
                using var batch = ipc.ReadNextRecordBatch();
                rows.Add((batch.Schema.Metadata["rerun:entity_path"],
                    ((DoubleArray)((ListArray)batch.Column("Scalars:scalars")).Values).Values[0],
                    ((Int64Array)batch.Column("log_tick")).Values[0],
                    ((TimestampArray)batch.Column("source_time")).Values[0]));
            }
            return rows;
        }

        private sealed class Accessors : IFoxRunGeneratedTransportSource
        {
            internal ulong Sequence;
            internal readonly List<IFoxRunGeneratedMemberAccess> Members = new List<IFoxRunGeneratedMemberAccess>();
            public int FoxRunTransport_MemberCount => Members.Count;
            public IFoxRunGeneratedMemberAccess FoxRunTransport_GetMember(int index) => Members[index];
            internal int SequenceReads;
            internal bool FailSequence { get; set; }

            public ulong FoxRunTransport_GetCaptureSequence(int topicIndex)
            {
                SequenceReads++;
                return FailSequence ? throw new InvalidOperationException("Unavailable sequence") : Sequence;
            }
        }
    }
}
