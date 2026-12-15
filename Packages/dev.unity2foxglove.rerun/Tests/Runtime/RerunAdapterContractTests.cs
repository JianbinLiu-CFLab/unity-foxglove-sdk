// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Tests/Runtime
// Purpose: Behavioral Unity EditMode tests for the FileOnly Rerun transport adapter.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.IO.Rrd;
using UnityEngine;
using RerunLogMsg = Rerun.LogMsg.V1Alpha1;

namespace Unity.FoxgloveSDK.Rerun.Tests
{
    public sealed class RerunAdapterContractTests
    {
        [Test]
        public void MapTopicNormalizesSlashBoundaries()
        {
            Assert.That(
                RerunEntityPathMapper.MapTopic("/cmd/velocity/"),
                Is.EqualTo("telemetry/cmd/velocity"));
        }

        [Test]
        public void MapTopicRejectsRootOnlyAndEmptyTopics()
        {
            Assert.Throws<ArgumentException>(
                () => RerunEntityPathMapper.MapTopic("///"));
            Assert.Throws<ArgumentException>(
                () => RerunEntityPathMapper.MapTopic(string.Empty));
            Assert.Throws<ArgumentException>(
                () => RerunEntityPathMapper.MapTopic("   "));
        }

        [Test]
        public void TimelineBuilderHandlesBoundaryValuesAndRejectsUnsignedOverflow()
        {
            Assert.That(
                RerunTimelineBuilder.TryBuild(0UL, 0UL, out var zeroSnapshot, out var zeroReason),
                Is.True,
                zeroReason);
            Assert.That(zeroSnapshot, Is.Not.Null);
            Assert.That(zeroSnapshot.GetLogTick(), Is.EqualTo(0L));

            var maxSigned = (ulong)long.MaxValue;
            Assert.That(
                RerunTimelineBuilder.TryBuild(maxSigned, maxSigned, out var maxSnapshot, out var maxReason),
                Is.True,
                maxReason);
            Assert.That(maxSnapshot, Is.Not.Null);
            Assert.That(maxSnapshot.GetLogTick(), Is.EqualTo(long.MaxValue));

            Assert.That(
                RerunTimelineBuilder.TryBuild(maxSigned + 1UL, 0UL, out _, out var timeOverflowReason),
                Is.False);
            Assert.That(timeOverflowReason, Is.Not.Empty);

            Assert.That(
                RerunTimelineBuilder.TryBuild(0UL, maxSigned + 1UL, out _, out var seqOverflowReason),
                Is.False);
            Assert.That(seqOverflowReason, Is.Not.Empty);

            Assert.That(
                RerunTimelineBuilder.TryBuild(ulong.MaxValue, ulong.MaxValue, out _, out _),
                Is.False);
        }

        [Test]
        public void StatusReportsOneObservedPublishContractWhenReady()
        {
            var session = CreateRerunSessionForTest(1, "status-ready");
            var path = session.RecordingPath;
            try
            {
                var status = session.CaptureStatus(
                    FoxRunTransportCapabilities.Publish);
                Assert.That(status.Publish.Selected, Is.True);
                Assert.That(status.Publish.State, Is.EqualTo(
                    FoxRunTransportObservedState.Ready));
                Assert.That(status.Publish.ObservedContractCount, Is.EqualTo(1));
                Assert.That(status.Publish.ReadyContractCount, Is.EqualTo(1));
                Assert.That(status.Publish.FailedContractCount, Is.EqualTo(0));
                Assert.That(status.Subscribe.Selected, Is.False);
            }
            finally
            {
                session.Dispose();
                DeleteRerunFileForTest(path);
            }
        }

        [Test]
        public void StatusReportsFailedContractWhenOutputInitializationFails()
        {
            var blockingFile = CreateBlockingTempFileForTest();
            var impossiblePath = Path.Combine(blockingFile, "nested", "status-failed.rrd");
            var session = new RerunTransportSession(
                1,
                "status-failed",
                impossiblePath,
                16,
                1,
                5000);
            try
            {
                Assert.That(session.IsRunning, Is.False);
                Assert.That(session.Diagnostics.IsFaulted, Is.True);

                var status = session.CaptureStatus(
                    FoxRunTransportCapabilities.Publish);
                Assert.That(status.Publish.Selected, Is.True);
                Assert.That(status.Publish.State, Is.EqualTo(
                    FoxRunTransportObservedState.Failed));
                Assert.That(status.Publish.ObservedContractCount, Is.EqualTo(1));
                Assert.That(status.Publish.ReadyContractCount, Is.EqualTo(0));
                Assert.That(status.Publish.FailedContractCount, Is.EqualTo(1));
                Assert.That(status.Publish.Diagnostic.HasValue, Is.True);
                Assert.That(status.Publish.Diagnostic.Value.Code, Is.EqualTo("RERUN_OUTPUT"));
            }
            finally
            {
                session.Dispose();
                DeleteRerunFileForTest(blockingFile);
            }
        }

        [Test]
        public void StatusReportsStoppedAndUnselectedDirectionsAfterDispose()
        {
            var session = CreateRerunSessionForTest(1, "status-stopped");
            var path = session.RecordingPath;
            session.Dispose();
            session.Dispose();
            try
            {
                var stopped = session.CaptureStatus(
                    FoxRunTransportCapabilities.Publish);
                Assert.That(stopped.Publish.State, Is.EqualTo(
                    FoxRunTransportObservedState.Stopped));
                Assert.That(stopped.Publish.ObservedContractCount, Is.EqualTo(1));
                Assert.That(stopped.Publish.ReadyContractCount, Is.EqualTo(0));
                Assert.That(stopped.Publish.FailedContractCount, Is.EqualTo(0));

                var unselected = session.CaptureStatus((FoxRunTransportCapabilities)0);
                Assert.That(unselected.Publish.Selected, Is.False);
                Assert.That(unselected.Subscribe.Selected, Is.False);
            }
            finally
            {
                DeleteRerunFileForTest(path);
            }
        }

        [Test]
        public void ProviderRejectsInvalidConfigurationAndUnwritablePath()
        {
            var blockingFile = CreateBlockingTempFileForTest();
            var gameObject = new GameObject("RerunTransportProviderValidationTest");
            try
            {
                var provider = gameObject.AddComponent<RerunTransportProvider>();

                provider.ConfigureFileOnly(string.Empty, Path.Combine(Path.GetTempPath(), "invalid-app.rrd"));
                Assert.That(provider.TryCaptureSession(1, out var emptyAppSession, out var emptyAppReason), Is.False);
                Assert.That(emptyAppSession, Is.Null);
                Assert.That(emptyAppReason, Is.Not.Empty);

                provider.ConfigureFileOnly("valid-app", string.Empty);
                Assert.That(provider.TryCaptureSession(2, out var emptyPathSession, out var emptyPathReason), Is.False);
                Assert.That(emptyPathSession, Is.Null);
                Assert.That(emptyPathReason, Is.Not.Empty);

                provider.ConfigureFileOnly("valid-app", Path.GetTempPath());
                Assert.That(provider.TryCaptureSession(3, out var dirSession, out var dirReason), Is.False);
                Assert.That(dirSession, Is.Null);
                Assert.That(dirReason, Is.Not.Empty);

                var unwritablePath = Path.Combine(blockingFile, "cannot-create-dir", "out.rrd");
                provider.ConfigureFileOnly("valid-app", unwritablePath);
                Assert.That(provider.TryCaptureSession(4, out var ioSession, out var ioReason), Is.False);
                Assert.That(ioSession, Is.Null);
                Assert.That(ioReason, Is.Not.Empty);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
                DeleteRerunFileForTest(blockingFile);
            }
        }

        [Test]
        public void ManagerRerunOnlyScalarPublishWritesVerifiableRrdAndReleasesHandle()
        {
            var tempDir = CreateTempDirectoryForTest();
            var configuredPath = Path.Combine(tempDir, "manager-scalars.rrd");
            var gameObject = new GameObject("RerunManagerVerticalSliceTest");
            try
            {
                var manager = gameObject.AddComponent<FoxgloveManager>();
                SetManagerFoxgloveOutputEnabledForTest(manager, false);
                var provider = gameObject.AddComponent<RerunTransportProvider>();
                provider.ConfigureFileOnly("plan226b-unity", configuredPath, 256, 16, 5000);
                manager.ConfigureFoxRunTransports(
                    new[] { RerunTransportProvider.ProviderId },
                    subscriptionsEnabled: false,
                    subscribeTransportId: null);

                manager.StartServer();

                Assert.That(manager.IsRunning, Is.False, "Foxglove WebSocket must remain off in Rerun-only mode.");
                Assert.That(manager.LastFoxRunTransportSessionCaptureError, Is.Null);
                Assert.That(manager.ActiveFoxRunTransportSession, Is.Not.Null);

                var statuses = manager.CaptureFoxRunTransportStatuses();
                Assert.That(statuses.Count, Is.EqualTo(1));
                Assert.That(statuses[0].ProviderId.Value, Is.EqualTo(RerunTransportProvider.ProviderId));
                Assert.That(statuses[0].State, Is.EqualTo(FoxRunTransportObservedState.Ready));
                Assert.That(statuses[0].Publish.ObservedContractCount, Is.EqualTo(1));
                Assert.That(statuses[0].Publish.ReadyContractCount, Is.EqualTo(1));
                Assert.That(statuses[0].Publish.FailedContractCount, Is.EqualTo(0));
                foreach (var diag in statuses[0].Diagnostics)
                    Assert.That(diag.Code, Is.Not.EqualTo("FOXTRANSPORT003"));

                Assert.That(
                    manager.ActiveFoxRunTransportSession.TryGetPublishTransport(
                        new FoxRunTransportId(RerunTransportProvider.ProviderId),
                        out var capturedSession),
                    Is.True);
                var rerunSession = (RerunTransportSession)capturedSession;
                var recordingPath = rerunSession.RecordingPath;

                const int sampleCount = 100;
                const ulong baseTimeNs = 1_700_000_000_000_000_000UL;
                for (var index = 0; index < sampleCount; index++)
                {
                    var request = new FoxRunOrdinaryPayloadRequest(
                        "pub-scalar-1",
                        "/plan226b/scalar",
                        "double",
                        index + 0.5d,
                        baseTimeNs + (ulong)index * 1_000_000UL,
                        (ulong)(index + 1),
                        FoxRunDeliveryPolicy.ProviderDefault);
                    var publishResult = manager.PublishOrdinaryTransport(
                        RerunTransportProvider.ProviderId,
                        in request);
                    Assert.That(
                        publishResult.State,
                        Is.EqualTo(FoxRunTransportRouteResultState.Accepted),
                        publishResult.Reason);
                }

                InvokePrivateLifecycleForTest(manager, "OnDisable");

                Assert.That(manager.ActiveFoxRunTransportSession, Is.Null);
                Assert.That(rerunSession.Diagnostics.IsRunning, Is.False);
                Assert.That(rerunSession.Diagnostics.Faulted, Is.EqualTo(0));
                Assert.That(rerunSession.Diagnostics.Dropped, Is.EqualTo(0));
                Assert.That(rerunSession.Diagnostics.StopTimedOut, Is.False);
                Assert.That(rerunSession.Diagnostics.Written, Is.EqualTo(sampleCount));
                Assert.That(File.Exists(recordingPath), Is.True);

                // Verify the OS file handle is released after shutdown.
                using (var exclusive = new FileStream(
                           recordingPath,
                           FileMode.Open,
                           FileAccess.ReadWrite,
                           FileShare.None))
                {
                    Assert.That(exclusive.Length, Is.GreaterThan(RrdConstants.StreamHeaderSize + RrdConstants.StreamFooterFixedSize));
                }

                var summary = ReadRrdScalarSummaryForTest(recordingPath);
                Assert.That(summary.SawStreamFooter, Is.True);
                Assert.That(summary.SetStoreInfoCount, Is.EqualTo(1));
                Assert.That(summary.Records.Count, Is.EqualTo(sampleCount));
                for (var index = 0; index < sampleCount; index++)
                {
                    var record = summary.Records[index];
                    Assert.That(record.EntityPath, Is.EqualTo("telemetry/plan226b/scalar"));
                    Assert.That(record.SourceTimeNs, Is.EqualTo((long)(baseTimeNs + (ulong)index * 1_000_000UL)));
                    Assert.That(record.LogTick, Is.EqualTo(index + 1));
                    Assert.That(record.ScalarValue, Is.EqualTo(index + 0.5d).Within(1e-12));
                }
                var evidence = Environment.GetEnvironmentVariable("RERUN_VALIDATION_OUTPUT");
                if (!string.IsNullOrEmpty(evidence))
                    File.Copy(recordingPath, Path.Combine(evidence, Path.GetFileName(recordingPath)));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
                DeleteTempDirectoryForTest(tempDir);
            }
        }

        [Test]
        public void DestroyingAndDisablingProviderUnregistersFromManagerCleanly()
        {
            var tempDir = CreateTempDirectoryForTest();
            var configuredPath = Path.Combine(tempDir, "lifecycle-unregister.rrd");
            var gameObject = new GameObject("RerunLifecycleUnregisterTest");
            try
            {
                var manager = gameObject.AddComponent<FoxgloveManager>();
                SetManagerFoxgloveOutputEnabledForTest(manager, false);
                var provider = gameObject.AddComponent<RerunTransportProvider>();
                provider.ConfigureFileOnly("lifecycle-test", configuredPath, 32, 1, 5000);
                manager.ConfigureFoxRunTransports(
                    new[] { RerunTransportProvider.ProviderId },
                    subscriptionsEnabled: false,
                    subscribeTransportId: null);

                InvokePrivateLifecycleForTest(provider, "OnEnable");
                manager.StartServer();
                Assert.That(manager.ActiveFoxRunTransportSession, Is.Not.Null);
                InvokePrivateLifecycleForTest(manager, "OnDisable");

                // Disable -> unregisters cleanly; next capture fails with Missing (not ProviderFailed).
                provider.enabled = false;
                InvokePrivateLifecycleForTest(provider, "OnDisable");
                manager.StartServer();
                Assert.That(manager.ActiveFoxRunTransportSession, Is.Null);
                Assert.That(manager.LastFoxRunTransportSessionCaptureError.HasValue, Is.True);
                Assert.That(
                    manager.LastFoxRunTransportSessionCaptureError.Value.Code,
                    Is.EqualTo(FoxRunTransportSessionCaptureFailure.Missing));

                // Re-enable -> re-registers cleanly.
                provider.enabled = true;
                InvokePrivateLifecycleForTest(provider, "OnEnable");
                manager.StartServer();
                Assert.That(manager.ActiveFoxRunTransportSession, Is.Not.Null);
                InvokePrivateLifecycleForTest(manager, "OnDisable");

                // Destroy -> unregisters cleanly; no MissingReferenceException and replacement has no Conflict.
                InvokePrivateLifecycleForTest(provider, "OnDestroy");
                UnityEngine.Object.DestroyImmediate(provider);
                manager.StartServer();
                Assert.That(manager.ActiveFoxRunTransportSession, Is.Null);
                Assert.That(manager.LastFoxRunTransportSessionCaptureError.HasValue, Is.True);
                Assert.That(
                    manager.LastFoxRunTransportSessionCaptureError.Value.Code,
                    Is.EqualTo(FoxRunTransportSessionCaptureFailure.Missing));

                var replacement = gameObject.AddComponent<RerunTransportProvider>();
                replacement.ConfigureFileOnly("lifecycle-replacement", configuredPath, 32, 1, 5000);
                InvokePrivateLifecycleForTest(replacement, "OnEnable");
                manager.StartServer();
                Assert.That(manager.ActiveFoxRunTransportSession, Is.Not.Null);
                InvokePrivateLifecycleForTest(manager, "OnDisable");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
                DeleteTempDirectoryForTest(tempDir);
            }
        }

        [Test]
        public void RestartUsesAUniqueRecordingPathAndPreservesPreviousFileContents()
        {
            var tempDir = CreateTempDirectoryForTest();
            var configuredPath = Path.Combine(tempDir, "unity2foxglove-rerun-restart.rrd");
            try
            {
                var first = new RerunTransportSession(1, "restart", configuredPath, 16, 1, 5000);
                var firstPath = first.RecordingPath;
                Assert.That(
                    PublishDoubleScalarForTest(first, "/restart/value", 11.25d, 1000UL, 1UL).State,
                    Is.EqualTo(FoxRunTransportRouteResultState.Accepted));
                first.Dispose();
                var firstBytes = File.ReadAllBytes(firstPath);

                var second = new RerunTransportSession(2, "restart", configuredPath, 16, 1, 5000);
                var secondPath = second.RecordingPath;
                Assert.That(
                    PublishDoubleScalarForTest(second, "/restart/value", 22.5d, 2000UL, 2UL).State,
                    Is.EqualTo(FoxRunTransportRouteResultState.Accepted));
                second.Dispose();

                Assert.That(secondPath, Is.Not.EqualTo(firstPath));
                Assert.That(File.Exists(firstPath), Is.True);
                Assert.That(File.Exists(secondPath), Is.True);
                Assert.That(File.ReadAllBytes(firstPath), Is.EqualTo(firstBytes));

                var firstSummary = ReadRrdScalarSummaryForTest(firstPath);
                var secondSummary = ReadRrdScalarSummaryForTest(secondPath);
                Assert.That(firstSummary.Records.Count, Is.EqualTo(1));
                Assert.That(firstSummary.Records[0].ScalarValue, Is.EqualTo(11.25d).Within(1e-12));
                Assert.That(secondSummary.Records.Count, Is.EqualTo(1));
                Assert.That(secondSummary.Records[0].ScalarValue, Is.EqualTo(22.5d).Within(1e-12));
            }
            finally
            {
                DeleteTempDirectoryForTest(tempDir);
            }
        }

        [Test]
        public void QueueCapacityExhaustionDropsAndReportsUnavailableWithoutThrowing()
        {
            var tempDir = CreateTempDirectoryForTest();
            var configuredPath = Path.Combine(tempDir, "queue-drop.rrd");
            var session = new RerunTransportSession(
                1,
                "queue-drop",
                configuredPath,
                maximumQueueMessages: 1,
                maximumQueueBytes: 256L,
                shutdownTimeoutMilliseconds: 5000);
            try
            {
                var result = PublishDoubleScalarForTest(session, "/drop/metric", 42.0d, 100UL, 1UL);
                Assert.That(result.State, Is.EqualTo(FoxRunTransportRouteResultState.Unavailable));
                Assert.That(result.Reason, Is.Not.Empty);
                Assert.That(session.Diagnostics.Dropped, Is.EqualTo(1));
                Assert.That(session.Diagnostics.Written, Is.EqualTo(0));
            }
            finally
            {
                session.Dispose();
                DeleteTempDirectoryForTest(tempDir);
            }
        }

        [Test]
        public void UnsupportedPayloadsAndSubscribeAreExplicitlyRejected()
        {
            var session = CreateRerunSessionForTest(1, "rejections");
            var path = session.RecordingPath;
            try
            {
                var badRequest = new FoxRunOrdinaryPayloadRequest(
                    "pub-1",
                    "/bad/payload",
                    "System.Object",
                    new object(),
                    100UL,
                    1UL,
                    FoxRunDeliveryPolicy.ProviderDefault);
                Assert.That(session.TryMap(in badRequest, out _, out var mapReason), Is.False);
                Assert.That(mapReason, Is.Not.Empty);

                var badEncodingRoute = new FoxRunTransportPublishRoute(
                    "pub-1",
                    "/bad/encoding",
                    "json",
                    new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 },
                    100UL,
                    1UL,
                    FoxRunDeliveryPolicy.ProviderDefault,
                    "json",
                    string.Empty);
                Assert.That(
                    session.Publish(in badEncodingRoute).State,
                    Is.EqualTo(FoxRunTransportRouteResultState.Rejected));

                var subscribeRoute = new FoxRunTransportSubscribeRoute(
                    "sub-1",
                    "/inbound/topic",
                    "double",
                    1024,
                    FoxRunDeliveryPolicy.ProviderDefault,
                    (_, __, ___) => { },
                    "scalar");
                Assert.That(
                    session.Subscribe(in subscribeRoute).State,
                    Is.EqualTo(FoxRunTransportRouteResultState.Rejected));
            }
            finally
            {
                session.Dispose();
                DeleteRerunFileForTest(path);
            }
        }

        private static RerunTransportSession CreateRerunSessionForTest(
            ulong generation,
            string applicationId)
        {
            return new RerunTransportSession(
                generation,
                applicationId,
                Path.Combine(
                    Path.GetTempPath(),
                    "unity2foxglove-rerun-contract-" + Guid.NewGuid().ToString("N") + ".rrd"),
                16,
                1,
                5000);
        }

        private static FoxRunTransportPublishResult PublishDoubleScalarForTest(
            RerunTransportSession session,
            string topic,
            double value,
            ulong logTimeNs,
            ulong sequence)
        {
            var route = new FoxRunTransportPublishRoute(
                "pub-test",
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

        private static void SetManagerFoxgloveOutputEnabledForTest(
            FoxgloveManager manager,
            bool enabled)
        {
            var field = typeof(FoxgloveManager).GetField(
                "_foxgloveOutputEnabled",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null);
            field.SetValue(manager, enabled);
        }

        private static void InvokePrivateLifecycleForTest(object target, string methodName)
        {
            var method = target.GetType().GetMethod(
                methodName,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, "Expected private lifecycle method " + methodName);
            method.Invoke(target, null);
        }

        private static string CreateBlockingTempFileForTest()
        {
            var path = Path.Combine(
                Path.GetTempPath(),
                "unity2foxglove-rerun-block-" + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllBytes(path, new byte[] { 1 });
            return path;
        }

        private static string CreateTempDirectoryForTest()
        {
            var directory = Path.Combine(
                Path.GetTempPath(),
                "unity2foxglove-rerun-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            return directory;
        }

        private static void DeleteTempDirectoryForTest(string directory)
        {
            if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }

        private static void DeleteRerunFileForTest(string path)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                File.Delete(path);
        }

        private static RrdScalarSummaryForTest ReadRrdScalarSummaryForTest(string path)
        {
            var bytes = File.ReadAllBytes(path);
            Assert.That(bytes.Length, Is.GreaterThanOrEqualTo(RrdConstants.StreamHeaderSize));
            for (var index = 0; index < RrdConstants.FourCC.Length; index++)
                Assert.That(bytes[index], Is.EqualTo(RrdConstants.FourCC[index]));

            var sawFooter = HasRrdStreamFooterForTest(bytes);
            var dataEnd = sawFooter
                ? bytes.Length - RrdConstants.StreamFooterFixedSize
                : bytes.Length;

            var setStoreInfoCount = 0;
            var records = new List<RrdScalarRecordForTest>();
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
                    Assert.That(batch, Is.Not.Null);
                    var entityPath = batch.Schema.Metadata["rerun:entity_path"];
                    var sourceTime = ((TimestampArray)batch.Column("source_time")).Values[0];
                    var logTick = ((Int64Array)batch.Column("log_tick")).GetValue(0).Value;
                    var scalarList = (ListArray)batch.Column("Scalars:scalars");
                    var scalarValue = ((DoubleArray)scalarList.Values).GetValue(0).Value;
                    records.Add(new RrdScalarRecordForTest(
                        entityPath,
                        sourceTime,
                        logTick,
                        scalarValue));
                }
            }

            return new RrdScalarSummaryForTest(sawFooter, setStoreInfoCount, records);
        }

        private static bool HasRrdStreamFooterForTest(byte[] bytes)
        {
            if (bytes.Length < RrdConstants.StreamFooterFixedSize)
                return false;
            var fixedOffset = bytes.Length - RrdConstants.StreamFooterStaticPartSize;
            return bytes[fixedOffset] == (byte)'R'
                   && bytes[fixedOffset + 1] == (byte)'R'
                   && bytes[fixedOffset + 2] == (byte)'F'
                   && bytes[fixedOffset + 3] == (byte)'2'
                   && bytes[fixedOffset + 4] == (byte)'F'
                   && bytes[fixedOffset + 5] == (byte)'O'
                   && bytes[fixedOffset + 6] == (byte)'O'
                   && bytes[fixedOffset + 7] == (byte)'T';
        }

        private readonly struct RrdScalarRecordForTest
        {
            internal RrdScalarRecordForTest(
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

        private sealed class RrdScalarSummaryForTest
        {
            internal RrdScalarSummaryForTest(
                bool sawStreamFooter,
                int setStoreInfoCount,
                List<RrdScalarRecordForTest> records)
            {
                SawStreamFooter = sawStreamFooter;
                SetStoreInfoCount = setStoreInfoCount;
                Records = records;
            }

            internal bool SawStreamFooter { get; }
            internal int SetStoreInfoCount { get; }
            internal List<RrdScalarRecordForTest> Records { get; }
        }
    }
}
