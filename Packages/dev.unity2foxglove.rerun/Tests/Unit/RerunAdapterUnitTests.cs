// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Tests/Unit
// Purpose: CI-executed .NET xUnit behavioral tests for the FileOnly Rerun transport adapter.

using System;
using System.Collections.Generic;
using System.IO;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Unity.FoxgloveSDK.Components;
using Unity.RerunSDK.IO.Rrd;
using UnityEngine;
using Xunit;
using RerunLogMsg = Rerun.LogMsg.V1Alpha1;

namespace Unity.FoxgloveSDK.Rerun.UnitTests
{
    public sealed class RerunAdapterUnitTests
    {
        [Fact]
        public void RegistryCapturesProviderStatusWithoutFoxTransport003AndWritesVerifiableRrd()
        {
            var tempDir = CreateRerunTempDirForUnitTest();
            var configuredPath = Path.Combine(tempDir, "ci-vertical-slice.rrd");
            var host = new GameObject("RerunCiHost");
            try
            {
                var manager = host.AddComponent<FoxgloveManager>();
                var provider = host.AddComponent<RerunTransportProvider>();
                provider.ConfigureFileOnly("plan226b-ci", configuredPath, 256, 16, 5000);

                var selection = new FoxRunTransportSelection(
                    new[] { RerunTransportProvider.ProviderId },
                    subscriptionsEnabled: false,
                    subscribeTransportId: null);
                Assert.True(
                    manager.Registry.TryCaptureSession(selection, 1UL, out var snapshot, out var failure),
                    failure.Reason);
                Assert.NotNull(snapshot);

                var statuses = snapshot.CaptureStatuses();
                Assert.Single(statuses);
                Assert.Equal(RerunTransportProvider.ProviderId, statuses[0].ProviderId.Value);
                Assert.Equal(FoxRunTransportObservedState.Ready, statuses[0].State);
                Assert.Equal(1, statuses[0].Publish.ObservedContractCount);
                Assert.Equal(1, statuses[0].Publish.ReadyContractCount);
                Assert.Equal(0, statuses[0].Publish.FailedContractCount);
                Assert.False(statuses[0].Subscribe.Selected);
                foreach (var diag in statuses[0].Diagnostics)
                    Assert.NotEqual("FOXTRANSPORT003", diag.Code);

                Assert.True(
                    snapshot.TryGetPublishTransport(
                        new FoxRunTransportId(RerunTransportProvider.ProviderId),
                        out var transportSession));
                var rerunSession = Assert.IsType<RerunTransportSession>(transportSession);
                var recordingPath = rerunSession.RecordingPath;

                const int sampleCount = 100;
                const ulong baseTimeNs = 1_700_000_000_000_000_000UL;
                for (var index = 0; index < sampleCount; index++)
                {
                    var req = new FoxRunOrdinaryPayloadRequest(
                        "pub-ci-1",
                        "/plan226b/scalar",
                        "double",
                        index + 0.25d,
                        baseTimeNs + (ulong)index * 1_000_000UL,
                        (ulong)(index + 1),
                        FoxRunDeliveryPolicy.ProviderDefault);
                    Assert.True(rerunSession.TryMap(in req, out var contribution, out var mapReason), mapReason);
                    var route = new FoxRunTransportPublishRoute(
                        req.StablePublisherId,
                        req.Topic,
                        contribution.LogicalSchemaName,
                        contribution.Payload,
                        req.LogTimeNs,
                        req.Sequence,
                        req.DeliveryPolicy,
                        contribution.MessageEncoding,
                        contribution.SchemaEncoding);
                    var result = rerunSession.Publish(in route);
                    Assert.Equal(FoxRunTransportRouteResultState.Accepted, result.State);
                }

                snapshot.Dispose();
                snapshot.Dispose();

                Assert.False(rerunSession.Diagnostics.IsRunning);
                Assert.Equal(0, rerunSession.Diagnostics.Faulted);
                Assert.Equal(0, rerunSession.Diagnostics.Dropped);
                Assert.False(rerunSession.Diagnostics.StopTimedOut);
                Assert.Equal(sampleCount, rerunSession.Diagnostics.Written);

                var stoppedStatus = rerunSession.CaptureStatus(FoxRunTransportCapabilities.Publish);
                Assert.Equal(FoxRunTransportObservedState.Stopped, stoppedStatus.Publish.State);
                Assert.Equal(1, stoppedStatus.Publish.ObservedContractCount);
                Assert.Equal(0, stoppedStatus.Publish.ReadyContractCount);
                Assert.Equal(0, stoppedStatus.Publish.FailedContractCount);

                var unselectedStatus = rerunSession.CaptureStatus((FoxRunTransportCapabilities)0);
                Assert.False(unselectedStatus.Publish.Selected);
                Assert.False(unselectedStatus.Subscribe.Selected);

                using (var exclusive = new FileStream(
                           recordingPath,
                           FileMode.Open,
                           FileAccess.ReadWrite,
                           FileShare.None))
                {
                    Assert.True(exclusive.Length > RrdConstants.StreamHeaderSize + RrdConstants.StreamFooterFixedSize);
                }

                var summary = ReadRrdSummaryForUnitTest(recordingPath);
                Assert.True(summary.SawStreamFooter);
                Assert.Equal(1, summary.SetStoreInfoCount);
                Assert.Equal(sampleCount, summary.Records.Count);
                for (var index = 0; index < sampleCount; index++)
                {
                    Assert.Equal("telemetry/plan226b/scalar", summary.Records[index].EntityPath);
                    Assert.Equal((long)(baseTimeNs + (ulong)index * 1_000_000UL), summary.Records[index].SourceTimeNs);
                    Assert.Equal(index + 1, summary.Records[index].LogTick);
                    Assert.Equal(index + 0.25d, summary.Records[index].ScalarValue, 12);
                }
            }
            finally
            {
                DeleteRerunTempDirForUnitTest(tempDir);
            }
        }

        [Fact]
        public void DestroyingAndDisablingProviderUnregistersWithoutMissingReferenceException()
        {
            var tempDir = CreateRerunTempDirForUnitTest();
            var configuredPath = Path.Combine(tempDir, "ci-lifecycle.rrd");
            var host = new GameObject("RerunLifecycleHost");
            try
            {
                var manager = host.AddComponent<FoxgloveManager>();
                var provider = host.AddComponent<RerunTransportProvider>();
                provider.ConfigureFileOnly("ci-lifecycle", configuredPath, 32, 1, 5000);
                var selection = new FoxRunTransportSelection(
                    new[] { RerunTransportProvider.ProviderId },
                    subscriptionsEnabled: false,
                    subscribeTransportId: null);

                provider.enabled = false;
                Assert.False(manager.Registry.TryCaptureSession(selection, 1UL, out var disabledSnapshot, out var disabledFailure));
                Assert.Null(disabledSnapshot);
                Assert.Equal(FoxRunTransportSessionCaptureFailure.Missing, disabledFailure.Code);

                provider.enabled = true;
                Assert.True(manager.Registry.TryCaptureSession(selection, 2UL, out var enabledSnapshot, out _));
                enabledSnapshot.Dispose();

                UnityEngine.Object.DestroyImmediate(provider);
                Assert.False(manager.Registry.TryCaptureSession(selection, 3UL, out var destroyedSnapshot, out var destroyedFailure));
                Assert.Null(destroyedSnapshot);
                Assert.Equal(FoxRunTransportSessionCaptureFailure.Missing, destroyedFailure.Code);

                var replacement = host.AddComponent<RerunTransportProvider>();
                replacement.ConfigureFileOnly("ci-replacement", configuredPath, 32, 1, 5000);
                Assert.True(manager.Registry.TryCaptureSession(selection, 4UL, out var replacementSnapshot, out var replacementFailure), replacementFailure.Reason);
                replacementSnapshot.Dispose();
            }
            finally
            {
                DeleteRerunTempDirForUnitTest(tempDir);
            }
        }

        [Fact]
        public void InitializationIoFailureReportsFailedStatusAndRejectsCapture()
        {
            var tempDir = CreateRerunTempDirForUnitTest();
            var blockingFile = Path.Combine(tempDir, "blocker.tmp");
            File.WriteAllBytes(blockingFile, new byte[] { 1 });
            var impossiblePath = Path.Combine(blockingFile, "nested", "failed.rrd");
            var host = new GameObject("RerunInitFailHost");
            try
            {
                using (var rawSession = new RerunTransportSession(1UL, "ci-io-fail", impossiblePath, 16, 1, 5000))
                {
                    Assert.False(rawSession.IsRunning);
                    Assert.True(rawSession.Diagnostics.IsFaulted);
                    var failedStatus = rawSession.CaptureStatus(FoxRunTransportCapabilities.Publish);
                    Assert.Equal(FoxRunTransportObservedState.Failed, failedStatus.Publish.State);
                    Assert.Equal(1, failedStatus.Publish.ObservedContractCount);
                    Assert.Equal(0, failedStatus.Publish.ReadyContractCount);
                    Assert.Equal(1, failedStatus.Publish.FailedContractCount);
                    Assert.True(failedStatus.Publish.Diagnostic.HasValue);
                    Assert.Equal("RERUN_OUTPUT", failedStatus.Publish.Diagnostic.Value.Code);
                }

                var provider = host.AddComponent<RerunTransportProvider>();
                provider.ConfigureFileOnly("ci-io-fail", impossiblePath, 16, 1, 5000);
                Assert.False(provider.TryCaptureSession(2UL, out var session, out var reason));
                Assert.Null(session);
                Assert.False(string.IsNullOrWhiteSpace(reason));

                provider.ConfigureFileOnly(string.Empty, Path.Combine(tempDir, "x.rrd"));
                Assert.False(provider.TryCaptureSession(3UL, out var emptyApp, out var emptyAppReason));
                Assert.Null(emptyApp);
                Assert.False(string.IsNullOrWhiteSpace(emptyAppReason));

                provider.ConfigureFileOnly("ci-dir", tempDir);
                Assert.False(provider.TryCaptureSession(4UL, out var dirSession, out var dirReason));
                Assert.Null(dirSession);
                Assert.False(string.IsNullOrWhiteSpace(dirReason));
            }
            finally
            {
                DeleteRerunTempDirForUnitTest(tempDir);
            }
        }

        [Fact]
        public void RestartPreservesPriorRrdBytesAndQueueExhaustionIncrementsDropped()
        {
            var tempDir = CreateRerunTempDirForUnitTest();
            var configuredPath = Path.Combine(tempDir, "ci-restart.rrd");
            try
            {
                string firstPath;
                byte[] firstBytes;
                using (var first = new RerunTransportSession(1UL, "restart", configuredPath, 16, 1, 5000))
                {
                    firstPath = first.RecordingPath;
                    Assert.Equal(
                        FoxRunTransportRouteResultState.Accepted,
                        PublishScalarForUnitTest(first, "/a/b", 3.5d, 100UL, 1UL).State);
                }
                firstBytes = File.ReadAllBytes(firstPath);

                string secondPath;
                using (var second = new RerunTransportSession(2UL, "restart", configuredPath, 16, 1, 5000))
                {
                    secondPath = second.RecordingPath;
                    Assert.Equal(
                        FoxRunTransportRouteResultState.Accepted,
                        PublishScalarForUnitTest(second, "/a/b", 7.5d, 200UL, 2UL).State);
                }

                Assert.NotEqual(firstPath, secondPath);
                Assert.Equal(firstBytes, File.ReadAllBytes(firstPath));
                Assert.Equal(3.5d, ReadRrdSummaryForUnitTest(firstPath).Records[0].ScalarValue, 12);
                Assert.Equal(7.5d, ReadRrdSummaryForUnitTest(secondPath).Records[0].ScalarValue, 12);

                using (var tinyQueue = new RerunTransportSession(3UL, "drop", configuredPath, 1, 256L, 5000))
                {
                    var dropResult = PublishScalarForUnitTest(tinyQueue, "/drop/x", 1.0d, 300UL, 3UL);
                    Assert.Equal(FoxRunTransportRouteResultState.Unavailable, dropResult.State);
                    Assert.Equal(1, tinyQueue.Diagnostics.Dropped);
                    Assert.Equal(0, tinyQueue.Diagnostics.Written);
                }
            }
            finally
            {
                DeleteRerunTempDirForUnitTest(tempDir);
            }
        }

        [Fact]
        public void TimelineTopicAndSubscribeBoundariesBehaveDeterministically()
        {
            Assert.Equal("telemetry/cmd/velocity", RerunEntityPathMapper.MapTopic("/cmd/velocity/"));
            Assert.Throws<ArgumentException>(() => RerunEntityPathMapper.MapTopic("///"));
            Assert.Throws<ArgumentException>(() => RerunEntityPathMapper.MapTopic("  "));

            Assert.True(RerunTimelineBuilder.TryBuild(0UL, 0UL, out var zeroSnap, out _));
            Assert.Equal(0L, zeroSnap.GetLogTick());
            var maxSigned = (ulong)long.MaxValue;
            Assert.True(RerunTimelineBuilder.TryBuild(maxSigned, maxSigned, out var maxSnap, out _));
            Assert.Equal(long.MaxValue, maxSnap.GetLogTick());
            Assert.False(RerunTimelineBuilder.TryBuild(maxSigned + 1UL, 0UL, out _, out _));
            Assert.False(RerunTimelineBuilder.TryBuild(0UL, maxSigned + 1UL, out _, out _));

            var tempDir = CreateRerunTempDirForUnitTest();
            try
            {
                using (var session = new RerunTransportSession(1UL, "bounds", Path.Combine(tempDir, "b.rrd"), 16, 1, 5000))
                {
                    var subscribeResult = session.Subscribe(new FoxRunTransportSubscribeRoute(
                        "sub",
                        "/in",
                        "double",
                        1024,
                        FoxRunDeliveryPolicy.ProviderDefault,
                        (_, __, ___) => { },
                        "scalar"));
                    Assert.Equal(FoxRunTransportRouteResultState.Rejected, subscribeResult.State);

                    var invalidTopic = PublishScalarForUnitTest(session, "///", 1.0d, 10UL, 1UL);
                    Assert.Equal(FoxRunTransportRouteResultState.Rejected, invalidTopic.State);
                }
            }
            finally
            {
                DeleteRerunTempDirForUnitTest(tempDir);
            }
        }

        private static FoxRunTransportPublishResult PublishScalarForUnitTest(
            RerunTransportSession session,
            string topic,
            double value,
            ulong logTimeNs,
            ulong sequence)
        {
            var route = new FoxRunTransportPublishRoute(
                "pub-unit",
                topic,
                "rerun.scalar.double",
                BitConverter.GetBytes(value),
                logTimeNs,
                sequence,
                FoxRunDeliveryPolicy.ProviderDefault,
                "scalar",
                string.Empty);
            return session.Publish(in route);
        }

        private static string CreateRerunTempDirForUnitTest()
        {
            var path = Path.Combine(
                Path.GetTempPath(),
                "unity2foxglove-rerun-xunit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static void DeleteRerunTempDirForUnitTest(string path)
        {
            if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }

        private static RrdSummaryForUnitTest ReadRrdSummaryForUnitTest(string path)
        {
            var bytes = File.ReadAllBytes(path);
            Assert.True(bytes.Length >= RrdConstants.StreamHeaderSize);
            for (var index = 0; index < RrdConstants.FourCC.Length; index++)
                Assert.Equal(RrdConstants.FourCC[index], bytes[index]);

            var sawFooter = bytes.Length >= RrdConstants.StreamFooterFixedSize
                && bytes[bytes.Length - RrdConstants.StreamFooterStaticPartSize] == (byte)'R'
                && bytes[bytes.Length - RrdConstants.StreamFooterStaticPartSize + 1] == (byte)'R'
                && bytes[bytes.Length - RrdConstants.StreamFooterStaticPartSize + 2] == (byte)'F'
                && bytes[bytes.Length - RrdConstants.StreamFooterStaticPartSize + 3] == (byte)'2'
                && bytes[bytes.Length - RrdConstants.StreamFooterStaticPartSize + 4] == (byte)'F'
                && bytes[bytes.Length - RrdConstants.StreamFooterStaticPartSize + 5] == (byte)'O'
                && bytes[bytes.Length - RrdConstants.StreamFooterStaticPartSize + 6] == (byte)'O'
                && bytes[bytes.Length - RrdConstants.StreamFooterStaticPartSize + 7] == (byte)'T';
            var dataEnd = sawFooter
                ? bytes.Length - RrdConstants.StreamFooterFixedSize
                : bytes.Length;

            var setStoreInfoCount = 0;
            var records = new List<RrdScalarRowForUnitTest>();
            var offset = RrdConstants.StreamHeaderSize;
            while (offset < dataEnd)
            {
                var kind = BitConverter.ToUInt64(bytes, offset);
                var payloadLength = checked((int)BitConverter.ToUInt64(bytes, offset + 8));
                offset += RrdConstants.MessageHeaderSize;
                var payload = new byte[payloadLength];
                Buffer.BlockCopy(bytes, offset, payload, 0, payloadLength);
                offset += payloadLength;

                if (kind == RrdConstants.MsgKindEnd)
                    break;
                if (kind == RrdConstants.MsgKindSetStoreInfo)
                {
                    setStoreInfoCount++;
                    continue;
                }
                if (kind != RrdConstants.MsgKindArrowMsg)
                    continue;

                var arrowMsg = RerunLogMsg.ArrowMsg.Parser.ParseFrom(payload);
                using (var stream = new MemoryStream(arrowMsg.Payload.ToByteArray()))
                using (var reader = new ArrowStreamReader(stream))
                {
                    var batch = reader.ReadNextRecordBatch();
                    Assert.NotNull(batch);
                    var entityPath = batch.Schema.Metadata["rerun:entity_path"];
                    var sourceTime = ((TimestampArray)batch.Column("source_time")).Values[0];
                    var logTick = ((Int64Array)batch.Column("log_tick")).GetValue(0).Value;
                    var scalarList = (ListArray)batch.Column("Scalars:scalars");
                    var scalarValue = ((DoubleArray)scalarList.Values).GetValue(0).Value;
                    records.Add(new RrdScalarRowForUnitTest(
                        entityPath,
                        sourceTime,
                        logTick,
                        scalarValue));
                }
            }

            return new RrdSummaryForUnitTest(sawFooter, setStoreInfoCount, records);
        }

        private readonly struct RrdScalarRowForUnitTest
        {
            internal RrdScalarRowForUnitTest(
                string entityPath,
                long sourceTimeNs,
                long logTick,
                double scalarValue)
            {
                EntityPath = entityPath;
                SourceTimeNs = sourceTimeNs;
                LogTick = logTick;
                ScalarValue = scalarValue;
            }

            internal string EntityPath { get; }
            internal long SourceTimeNs { get; }
            internal long LogTick { get; }
            internal double ScalarValue { get; }
        }

        private sealed class RrdSummaryForUnitTest
        {
            internal RrdSummaryForUnitTest(
                bool sawStreamFooter,
                int setStoreInfoCount,
                List<RrdScalarRowForUnitTest> records)
            {
                SawStreamFooter = sawStreamFooter;
                SetStoreInfoCount = setStoreInfoCount;
                Records = records;
            }

            internal bool SawStreamFooter { get; }
            internal int SetStoreInfoCount { get; }
            internal List<RrdScalarRowForUnitTest> Records { get; }
        }
    }
}
