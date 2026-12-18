// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Apache.Arrow.Types;
using K4os.Compression.LZ4;
using Unity.FoxgloveSDK.Components;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.IO.Rrd;
using Unity.RerunSDK.Transport.Grpc;
using Xunit;
using RerunCommon = Rerun.Common.V1Alpha1;
using RerunLogMsg = Rerun.LogMsg.V1Alpha1;
using RerunSdkComms = Rerun.SdkComms.V1Alpha1;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunMappingLiveReconnectTests
    {
        internal sealed class DecodedRrdArchive
        {
            internal DecodedRrdArchive(string recordingId, List<RerunIngressRecording> rows)
            {
                RecordingId = recordingId;
                Rows = rows;
            }

            internal string RecordingId { get; }
            internal List<RerunIngressRecording> Rows { get; }
        }

        private sealed class LiveEpochCapture : MemoryStream, RerunGrpcClient.IWriteStreamAdapter
        {
            private volatile bool _failWrites;
            internal readonly ConcurrentQueue<string> StoreRecordingIds = new ConcurrentQueue<string>();
            internal readonly ConcurrentQueue<(string RecordingId, RerunIngressRecording Row)> Rows =
                new ConcurrentQueue<(string, RerunIngressRecording)>();

            internal void TriggerDisconnect() => _failWrites = true;

            public Task WriteAsync(RerunSdkComms.WriteMessagesRequest request, CancellationToken ct)
            {
                if (_failWrites)
                    return Task.FromException(new IOException("Simulated live receiver disconnect."));
                var logMsg = request?.LogMsg;
                if (logMsg != null)
                {
                    if (logMsg.MsgCase == RerunLogMsg.LogMsg.MsgOneofCase.SetStoreInfo)
                    {
                        var id = logMsg.SetStoreInfo?.Info?.StoreId?.RecordingId ?? string.Empty;
                        StoreRecordingIds.Enqueue(id);
                    }
                    else if (logMsg.MsgCase == RerunLogMsg.LogMsg.MsgOneofCase.ArrowMsg)
                    {
                        var id = logMsg.ArrowMsg?.StoreId?.RecordingId ?? string.Empty;
                        foreach (var row in DecodeLiveArrowRows(logMsg.ArrowMsg))
                            Rows.Enqueue((id, row));
                    }
                }
                return Task.CompletedTask;
            }

            public Task CompleteAsync() => Task.CompletedTask;
            public Task ResponseAsync => Task.CompletedTask;
        }

        [Theory]
        [InlineData(RerunOutputMode.LiveOnly)]
        [InlineData(RerunOutputMode.FileAndLive)]
        public void LiveReconnectPreservesRecordingIdentityAndDeliversPostReconnectFrames(RerunOutputMode mode)
        {
            var rrdPath = mode == RerunOutputMode.FileAndLive
                ? Path.Combine(
                    Path.GetTempPath(),
                    "rerun-live-reconnect-" + Guid.NewGuid().ToString("N") + ".rrd")
                : null;
            using var epoch0 = new LiveEpochCapture();
            using var epoch1 = new LiveEpochCapture();
            int receiverPhase = 0; // 0 = epoch0, 1 = offline, 2 = epoch1
            var client = new RerunGrpcClient(RerunGrpcEndpoint.Default, reconnectDelayMs: 50, reconnect: true)
            {
                CustomStreamFactory = (_, _) =>
                {
                    var phase = Volatile.Read(ref receiverPhase);
                    if (phase == 0)
                        return Task.FromResult<RerunGrpcClient.IWriteStreamAdapter>(epoch0);
                    if (phase == 2)
                        return Task.FromResult<RerunGrpcClient.IWriteStreamAdapter>(epoch1);
                    return Task.FromException<RerunGrpcClient.IWriteStreamAdapter>(
                        new IOException("Simulated live receiver offline."));
                }
            };

            using var session = new RerunTransportSession(29, "reconnect-semantic", rrdPath, 16, 262144L, 5000,
                deferStart: true, mode: mode);
            using var output = new RerunOutputSession(new RerunOutputSessionOptions
            {
                ApplicationId = "reconnect-semantic",
                OutputMode = mode,
                RrdPath = session.RecordingPath,
                MaximumQueueMessages = 16,
                MaximumQueueBytes = 262144L,
                MaximumLiveQueueMessages = 16,
                MaximumLiveQueueBytes = 262144L,
                ShutdownTimeoutMilliseconds = 5000
            }, null, client);
            typeof(RerunTransportSession).GetField("_output", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(session, output);

            ulong tick = 0;
            try
            {
                Assert.True(SpinWait.SpinUntil(() =>
                {
                    var status = session.CaptureStatus(FoxRunTransportCapabilities.Publish).Publish;
                    return status.IsReady && epoch0.StoreRecordingIds.Count >= 1;
                }, 30000), session.OutputDiagnostics.LastError);

                PublishLivePair(session, 4.5d, ref tick);
                Assert.True(SpinWait.SpinUntil(() => epoch0.Rows.Count >= 2, 15000), session.OutputDiagnostics.LastError);

                Volatile.Write(ref receiverPhase, 1);
                epoch0.TriggerDisconnect();
                var reconnectsBefore = output.LiveDiagnostics.ReconnectCount;
                PublishLivePair(session, 6.5d, ref tick);
                Assert.True(SpinWait.SpinUntil(() =>
                    output.LiveDiagnostics.ReconnectCount > reconnectsBefore, 15000),
                    session.OutputDiagnostics.LastError);

                var storesBeforeReconnect = output.LiveDiagnostics.SentStoreInfoCount;
                Volatile.Write(ref receiverPhase, 2);
                Assert.True(SpinWait.SpinUntil(() =>
                    output.LiveDiagnostics.SentStoreInfoCount > storesBeforeReconnect
                    && epoch1.StoreRecordingIds.Count >= 1, 15000),
                    session.OutputDiagnostics.LastError);

                var targetScalarTick = tick + 1;
                var targetScanTick = tick + 2;
                PublishLivePair(session, 9.25d, ref tick);
                Assert.True(SpinWait.SpinUntil(() =>
                    epoch1.Rows.Any(entry => entry.Row.Tick == (long)targetScalarTick)
                    && epoch1.Rows.Any(entry => entry.Row.Tick == (long)targetScanTick), 15000),
                    session.OutputDiagnostics.LastError);

                session.Dispose();

                var final = session.OutputDiagnostics;
                Assert.False(final.LiveStopTimedOut);
                Assert.Equal((long)tick, final.LiveAccepted);
                Assert.Equal(
                    final.LiveAccepted,
                    final.Live.SentDataCount + final.LiveUnsent + final.Live.DroppedCount);
                Assert.True(final.Live.SentStoreInfoCount >= 2);
                Assert.True(final.Live.ReconnectCount >= 1);

                var epoch0Id = epoch0.StoreRecordingIds.ToArray().First();
                var epoch1Id = epoch1.StoreRecordingIds.ToArray().First();
                Assert.False(string.IsNullOrWhiteSpace(epoch0Id));
                Assert.Equal(epoch0Id, epoch1Id);

                var epoch0Rows = epoch0.Rows.ToArray();
                Assert.All(epoch0Rows, entry => Assert.Equal(epoch0Id, entry.RecordingId));
                var round0Scalar = Assert.Single(epoch0Rows, entry => entry.Row.Tick == 1L).Row;
                Assert.Equal(4.5d, round0Scalar.Scalar, 6);
                Assert.True(round0Scalar.Time > 0);
                var round0Scan = Assert.Single(epoch0Rows, entry => entry.Row.Tick == 2L).Row;
                Assert.NotNull(round0Scan.Values);
                Assert.Equal(6, round0Scan.Values.Length);

                var epoch1Rows = epoch1.Rows.ToArray();
                Assert.All(epoch1Rows, entry => Assert.Equal(epoch0Id, entry.RecordingId));
                var targetScalar = Assert.Single(epoch1Rows, entry => entry.Row.Tick == (long)targetScalarTick).Row;
                Assert.Equal(9.25d, targetScalar.Scalar, 6);
                Assert.True(targetScalar.Time > round0Scalar.Time);
                var targetScan = Assert.Single(epoch1Rows, entry => entry.Row.Tick == (long)targetScanTick).Row;
                Assert.NotNull(targetScan.Values);
                Assert.Equal(6, targetScan.Values.Length);

                if (mode == RerunOutputMode.FileAndLive)
                {
                    Assert.Equal((long)tick, final.File.Written);
                    Assert.Equal(0, final.File.Dropped);
                    Assert.False(final.File.IsFaulted);
                    var archive = ReadRrdStoreAndRows(session.RecordingPath, requireFooter: true);
                    Assert.Equal(epoch0Id, archive.RecordingId);
                    Assert.Equal((int)tick, archive.Rows.Count);
                    Assert.Equal(4.5d, Assert.Single(archive.Rows, row => row.Tick == 1L).Scalar, 6);
                    Assert.Equal(6.5d, Assert.Single(archive.Rows, row => row.Tick == 3L).Scalar, 6);
                    Assert.Equal(9.25d, Assert.Single(archive.Rows, row => row.Tick == (long)targetScalarTick).Scalar, 6);
                }
                else
                {
                    Assert.Empty(session.RecordingPath);
                }
            }
            finally
            {
                session.Dispose();
                if (!session.Diagnostics.StopTimedOut
                    && !string.IsNullOrEmpty(session.RecordingPath)
                    && File.Exists(session.RecordingPath))
                {
                    File.Delete(session.RecordingPath);
                }
            }
        }

        internal static DecodedRrdArchive ReadRrdStoreAndRows(string path, bool requireFooter)
        {
            var rows = new List<RerunIngressRecording>();
            string recordingId = string.Empty;
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);
            Assert.True(stream.Length >= RrdConstants.StreamHeaderSize, "RRD file is shorter than stream header.");
            stream.Position = RrdConstants.StreamHeaderSize;
            while (stream.Position + 16 <= stream.Length)
            {
                var kind = reader.ReadUInt64();
                var length = checked((int)reader.ReadUInt64());
                if (kind == RrdConstants.MsgKindEnd)
                    return new DecodedRrdArchive(recordingId, rows);
                if (length < 0 || stream.Position + length > stream.Length)
                    break;
                var payload = reader.ReadBytes(length);
                if (kind == RrdConstants.MsgKindSetStoreInfo)
                {
                    var store = RerunLogMsg.SetStoreInfo.Parser.ParseFrom(payload);
                    if (!string.IsNullOrEmpty(store?.Info?.StoreId?.RecordingId))
                        recordingId = store.Info.StoreId.RecordingId;
                }
                else if (kind == RrdConstants.MsgKindArrowMsg)
                {
                    rows.AddRange(DecodeLiveArrowRows(RerunLogMsg.ArrowMsg.Parser.ParseFrom(payload)));
                }
            }

            if (requireFooter)
                throw new InvalidDataException("Missing RRD footer.");
            return new DecodedRrdArchive(recordingId, rows);
        }

        internal static List<RerunIngressRecording> DecodeLiveArrowRows(RerunLogMsg.ArrowMsg message)
        {
            var result = new List<RerunIngressRecording>();
            if (message == null || message.Payload == null || message.Payload.Length == 0)
                return result;
            var payloadBytes = message.Payload.ToByteArray();
            if (message.Compression == RerunCommon.Compression.Lz4)
            {
                var uncompressed = new byte[checked((int)message.UncompressedSize)];
                var decoded = LZ4Codec.Decode(
                    payloadBytes, 0, payloadBytes.Length,
                    uncompressed, 0, uncompressed.Length);
                Assert.Equal(uncompressed.Length, decoded);
                payloadBytes = uncompressed;
            }
            using var ipc = new ArrowStreamReader(new MemoryStream(payloadBytes));
            using var batch = ipc.ReadNextRecordBatch();
            if (batch == null || batch.Length == 0)
                return result;
            if (!batch.Schema.Metadata.TryGetValue("rerun:entity_path", out var entityPath))
                return result;
            var timeColumn = batch.Schema.GetFieldByName("source_time") != null
                ? batch.Column("source_time") as TimestampArray
                : null;
            var tickColumn = batch.Schema.GetFieldByName("log_tick") != null
                ? batch.Column("log_tick") as Int64Array
                : null;
            if (timeColumn == null || tickColumn == null)
                return result;

            for (int rowIndex = 0; rowIndex < batch.Length; rowIndex++)
            {
                var row = new RerunIngressRecording
                {
                    Entity = entityPath,
                    Time = timeColumn.Values[rowIndex],
                    Tick = tickColumn.Values[rowIndex]
                };
                foreach (var field in batch.Schema.FieldsList)
                {
                    if (!(batch.Column(field.Name) is ListArray list))
                        continue;
                    int start = list.ValueOffsets[rowIndex];
                    int count = list.ValueOffsets[rowIndex + 1] - start;
                    if (count <= 0)
                        continue;
                    switch (field.Name)
                    {
                        case "Points3D:positions":
                        case "Transform3D:quaternion":
                            var fixedList = (FixedSizeListArray)list.Values;
                            int stride = ((FixedSizeListType)fixedList.Data.DataType).ListSize;
                            var rawFloats = ((FloatArray)fixedList.Values).Values;
                            var slice = new float[count * stride];
                            for (int i = 0; i < slice.Length; i++)
                                slice[i] = rawFloats[start * stride + i];
                            row.Values = slice;
                            break;
                        case "Points3D:colors":
                            var rawColors = ((UInt32Array)list.Values).Values;
                            var colors = new uint[count];
                            for (int i = 0; i < count; i++)
                                colors[i] = rawColors[start + i];
                            row.Colors = colors;
                            break;
                        case "Scalars:scalars":
                            row.Scalar = ((DoubleArray)list.Values).Values[start];
                            break;
                        case "EncodedImage:blob":
                            var blobList = (ListArray)list.Values;
                            int blobStart = blobList.ValueOffsets[start];
                            int blobLength = blobList.ValueOffsets[start + 1] - blobStart;
                            var rawBytes = ((UInt8Array)blobList.Values).Values;
                            var bytes = new byte[blobLength];
                            for (int i = 0; i < blobLength; i++)
                                bytes[i] = rawBytes[blobStart + i];
                            row.Bytes = bytes;
                            break;
                        case "EncodedImage:media_type":
                            row.Mime = ((StringArray)list.Values).GetString(start);
                            break;
                    }
                }
                result.Add(row);
            }
            return result;
        }

        private static void PublishLivePair(RerunTransportSession session, double scalar, ref ulong tick)
        {
            var scan = new global::Foxglove.LaserScan { FrameId = "lidar", EndAngle = 1d, Ranges = { 2d, 3d } };
            foreach (object sample in new object[] { scalar, scan })
                Assert.Equal(1, RerunMappingRangeSensorTests.RouteMeasurement(session, sample, ++tick).Accepted);
        }
    }
}
