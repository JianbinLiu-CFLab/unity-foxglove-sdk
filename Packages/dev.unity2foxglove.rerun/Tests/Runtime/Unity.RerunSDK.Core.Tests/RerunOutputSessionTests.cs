// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime/Unity.RerunSDK.Core.Tests
// Purpose: Verifies the headless FileOnly Rerun output facade.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Apache.Arrow;
using Apache.Arrow.Ipc;
using Microsoft.Win32.SafeHandles;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;
using Unity.RerunSDK.IO.Rrd;
using Xunit;
using RerunLogMsg = Rerun.LogMsg.V1Alpha1;

public sealed class RerunOutputSessionTests
{
    [Fact]
    public void FileOnlyWritesKnownScalarsWithBoundedTimelineSnapshots()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "unity2rerun-plan226b-" + Guid.NewGuid().ToString("N") + ".rrd");
        try
        {
            using (var session = new RerunOutputSession(
                       new RerunOutputSessionOptions
                       {
                           ApplicationId = "plan226b",
                           RrdPath = path,
                           MaximumQueueMessages = 128,
                           MaximumQueueBytes = 2 * 1024 * 1024,
                           ShutdownTimeoutMilliseconds = 5000
                       }))
            {
                for (var index = 0; index < 100; index++)
                {
                    Assert.True(session.WriteScalar(
                        "telemetry/plan226b/scalar",
                        index + 0.5,
                        RerunTimelineSnapshot.Create(
                            1_700_000_000_000_000_000L + index,
                            index + 1)));
                }

                session.Flush();
                session.Stop();
                Assert.Equal(0, session.Diagnostics.Dropped);
                Assert.Equal(0, session.Diagnostics.Faulted);
            }

            var inspection = RrdInspector.InspectFile(path);
            Assert.True(inspection.SawStreamFooter);
            Assert.Equal(100, inspection.ArrowMsgCount);
            Assert.True(inspection.IsReleaseEvidenceAccepted);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void QueueAdmissionDropsWithoutBlockingWhenCapacityIsExhausted()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "unity2rerun-plan226b-drop-" + Guid.NewGuid().ToString("N") + ".rrd");
        try
        {
            using var session = new RerunOutputSession(
                new RerunOutputSessionOptions
                {
                    ApplicationId = "plan226b-drop",
                    RrdPath = path,
                    MaximumQueueMessages = 1,
                    MaximumQueueBytes = 512,
                    ShutdownTimeoutMilliseconds = 5000
                });

            var accepted = 0;
            for (var index = 0; index < 20; index++)
            {
                if (session.WriteScalar(
                        "telemetry/plan226b/drop",
                        index,
                        RerunTimelineSnapshot.Create(index + 1)))
                    accepted++;
            }

            session.Stop();
            Assert.InRange(accepted, 0, 20);
            Assert.True(session.Diagnostics.Dropped > 0);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void FileOnlyWritesTransform3DWithTimelineSnapshot()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "unity2rerun-plan226c-transform-"
            + Guid.NewGuid().ToString("N")
            + ".rrd");
        try
        {
            using (var session = new RerunOutputSession(
                       new RerunOutputSessionOptions
                       {
                           ApplicationId = "plan226c-transform",
                           RrdPath = path,
                           ShutdownTimeoutMilliseconds = 5000
                       }))
            {
                Assert.True(session.WriteTransform3D(
                    "telemetry/plan226c/pose",
                    1,
                    2,
                    3,
                    0,
                    0,
                    0,
                    1,
                    RerunTimelineSnapshot.Create(1_700_000_000_000_000_001L, 1)));
                session.Stop();
                Assert.Equal(0, session.Diagnostics.Faulted);
            }

            var inspection = RrdInspector.InspectFile(path);
            Assert.True(inspection.SawStreamFooter);
            Assert.Equal(1, inspection.ArrowMsgCount);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    // Minimal valid 1x1 RGB PNG (IHDR + zlib-compressed pixel + IEND).
    private static readonly byte[] ValidOneByOnePng =
    {
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
        0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01,
        0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53,
        0xDE, 0x00, 0x00, 0x00, 0x0C, 0x49, 0x44, 0x41,
        0x54, 0x78, 0x9C, 0x63, 0xF8, 0xCF, 0xC0, 0x00,
        0x00, 0x03, 0x01, 0x01, 0x00, 0xC9, 0xFE, 0x92,
        0xEF, 0x00, 0x00, 0x00, 0x00, 0x49, 0x45, 0x4E,
        0x44, 0xAE, 0x42, 0x60, 0x82
    };

    [Fact]
    public void FileOnlyWritesPointsAndEncodedImage()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "unity2rerun-plan226d-archetypes-"
            + Guid.NewGuid().ToString("N")
            + ".rrd");
        try
        {
            const long expectedSourceTimeNs = 1_700_000_000_000_000_002L;
            const long expectedLogTick = 2L;
            const uint expectedColor = 0xFF00AA55u;
            const float expectedRadius = 0.03f;

            using (var session = new RerunOutputSession(
                       new RerunOutputSessionOptions
                       {
                           ApplicationId = "plan226d-archetypes",
                           RrdPath = path,
                           ShutdownTimeoutMilliseconds = 5000
                       }))
            {
                var snapshot = RerunTimelineSnapshot.Create(expectedSourceTimeNs, expectedLogTick);
                Assert.True(session.WritePoints3D(
                    "telemetry/plan226d/points",
                    new[] { new RerunPoint3DValue(1.5f, -2.25f, 3.75f, expectedColor, expectedRadius) },
                    snapshot));
                Assert.True(session.WriteEncodedImage(
                    "telemetry/plan226d/image",
                    ValidOneByOnePng,
                    "image/png",
                    snapshot));
                session.Stop();
                Assert.Equal(0, session.Diagnostics.Faulted);
                Assert.Equal(0, session.Diagnostics.Dropped);
                Assert.Equal(2, session.Diagnostics.Written);
            }

            var inspection = RrdInspector.InspectFile(path);
            Assert.True(inspection.SawStreamFooter);
            Assert.Equal(2, inspection.ArrowMsgCount);
            Assert.True(inspection.IsReleaseEvidenceAccepted);

            var batches = ReadArrowBatchesFromRrd(path);
            Assert.Equal(2, batches.Count);

            var pointsBatch = batches[0];
            Assert.Equal("telemetry/plan226d/points", pointsBatch.Schema.Metadata["rerun:entity_path"]);
            Assert.Equal(expectedSourceTimeNs, Assert.IsType<TimestampArray>(pointsBatch.Column("source_time")).Values[0]);
            Assert.Equal(expectedLogTick, Assert.IsType<Int64Array>(pointsBatch.Column("log_tick")).GetValue(0));

            var posList = Assert.IsType<ListArray>(pointsBatch.Column("Points3D:positions"));
            var posFsl = Assert.IsType<FixedSizeListArray>(posList.Values);
            var posFloats = Assert.IsType<FloatArray>(posFsl.Values);
            Assert.Equal(1.5f, posFloats.GetValue(0));
            Assert.Equal(-2.25f, posFloats.GetValue(1));
            Assert.Equal(3.75f, posFloats.GetValue(2));

            var colorList = Assert.IsType<ListArray>(pointsBatch.Column("Points3D:colors"));
            Assert.Equal(expectedColor, Assert.IsType<UInt32Array>(colorList.Values).GetValue(0));

            var radiusList = Assert.IsType<ListArray>(pointsBatch.Column("Points3D:radii"));
            Assert.Equal(expectedRadius, Assert.IsType<FloatArray>(radiusList.Values).GetValue(0));

            var imageBatch = batches[1];
            Assert.Equal("telemetry/plan226d/image", imageBatch.Schema.Metadata["rerun:entity_path"]);
            Assert.Equal(expectedSourceTimeNs, Assert.IsType<TimestampArray>(imageBatch.Column("source_time")).Values[0]);
            Assert.Equal(expectedLogTick, Assert.IsType<Int64Array>(imageBatch.Column("log_tick")).GetValue(0));

            var blobOuter = Assert.IsType<ListArray>(imageBatch.Column("EncodedImage:blob"));
            var blobInner = Assert.IsType<ListArray>(blobOuter.Values);
            var blobBytes = Assert.IsType<UInt8Array>(blobInner.Values).Values.ToArray();
            Assert.Equal(ValidOneByOnePng, blobBytes);

            var mediaTypeList = Assert.IsType<ListArray>(imageBatch.Column("EncodedImage:media_type"));
            Assert.Equal("image/png", Assert.IsType<StringArray>(mediaTypeList.Values).GetString(0));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void EncodedImageExceedingBudgetIsRejected()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "unity2rerun-plan226d-image-budget-"
            + Guid.NewGuid().ToString("N")
            + ".rrd");
        try
        {
            using (var session = new RerunOutputSession(
                       new RerunOutputSessionOptions
                       {
                           ApplicationId = "plan226d-image-budget",
                           RrdPath = path,
                           MaximumQueueBytes = 1024,
                           ShutdownTimeoutMilliseconds = 5000
                       }))
            {
                var encodedBytes = new byte[4096];
                Assert.False(session.WriteEncodedImage(
                    "telemetry/plan226d/image-budget",
                    encodedBytes,
                    "image/png",
                    RerunTimelineSnapshot.Create(1, 1)));
                var diagnostics = session.Diagnostics;
                Assert.Equal(1, diagnostics.Dropped);
                Assert.Equal(0, diagnostics.Queued);
                Assert.Equal(0, diagnostics.Written);
                Assert.Equal(0, diagnostics.Faulted);
                Assert.False(string.IsNullOrWhiteSpace(diagnostics.LastError));
                session.Stop();
            }
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void PointCloudExceedingBudgetIsRejected()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "unity2rerun-plan226d-point-budget-"
            + Guid.NewGuid().ToString("N")
            + ".rrd");
        try
        {
            using (var session = new RerunOutputSession(
                       new RerunOutputSessionOptions
                       {
                           ApplicationId = "plan226d-point-budget",
                           RrdPath = path,
                           MaximumQueueBytes = 1024,
                           ShutdownTimeoutMilliseconds = 5000
                       }))
            {
                var points = new ThrowingPointList(128);
                Assert.False(session.WritePoints3D(
                    "telemetry/plan226d/point-budget",
                    points,
                    RerunTimelineSnapshot.Create(1, 1)));
                var diagnostics = session.Diagnostics;
                Assert.Equal(0, points.IndexerCalls);
                Assert.Equal(0, points.EnumeratorCalls);
                Assert.Equal(1, diagnostics.Dropped);
                Assert.Equal(0, diagnostics.Queued);
                Assert.Equal(0, diagnostics.Written);
                Assert.Equal(0, diagnostics.Faulted);
                Assert.False(string.IsNullOrWhiteSpace(diagnostics.LastError));
                session.Stop();
            }
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void LargePayloadAfterStopIsRejected()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "unity2rerun-plan226d-stopped-"
            + Guid.NewGuid().ToString("N")
            + ".rrd");
        try
        {
            using (var session = new RerunOutputSession(
                       new RerunOutputSessionOptions
                       {
                           ApplicationId = "plan226d-stopped",
                           RrdPath = path,
                           ShutdownTimeoutMilliseconds = 5000
                       }))
            {
                session.Stop();
                var points = new ThrowingPointList(128);
                Assert.False(session.WritePoints3D(
                    "telemetry/plan226d/stopped-points",
                    points,
                    RerunTimelineSnapshot.Create(1, 1)));
                Assert.False(session.WriteEncodedImage(
                    "telemetry/plan226d/stopped-image",
                    new byte[4096],
                    "image/png",
                    RerunTimelineSnapshot.Create(2, 2)));
                var diagnostics = session.Diagnostics;
                Assert.Equal(0, points.IndexerCalls);
                Assert.Equal(0, points.EnumeratorCalls);
                Assert.Equal(2, diagnostics.Dropped);
                Assert.Equal(0, diagnostics.Queued);
                Assert.Equal(0, diagnostics.Written);
                Assert.Equal(0, diagnostics.Faulted);
                Assert.False(string.IsNullOrWhiteSpace(diagnostics.LastError));
            }
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void RejectedPointCloudDoesNotEnumeratePoints()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "unity2rerun-plan226d-no-enum-"
            + Guid.NewGuid().ToString("N")
            + ".rrd");
        try
        {
            using (var session = new RerunOutputSession(
                       new RerunOutputSessionOptions
                       {
                           ApplicationId = "plan226d-no-enum",
                           RrdPath = path,
                           MaximumQueueBytes = 2048,
                           ShutdownTimeoutMilliseconds = 5000
                       }))
            {
                // 65 points * 32 bytes = 2080 > 2048 -> must reject before touching any element.
                var points = new ThrowingPointList(65);
                Assert.False(session.WritePoints3D(
                    "telemetry/plan226d/no-enum",
                    points,
                    RerunTimelineSnapshot.Create(1, 1)));
                Assert.Equal(0, points.IndexerCalls);
                Assert.Equal(0, points.EnumeratorCalls);
                Assert.Equal(1, session.Diagnostics.Dropped);
                Assert.Equal(0, session.Diagnostics.Faulted);
                session.Stop();
            }
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void RejectedPayloadUpdatesDiagnostics()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "unity2rerun-plan226d-diag-"
            + Guid.NewGuid().ToString("N")
            + ".rrd");
        try
        {
            using (var session = new RerunOutputSession(
                       new RerunOutputSessionOptions
                       {
                           ApplicationId = "plan226d-diag",
                           RrdPath = path,
                           MaximumQueueBytes = 1024,
                           ShutdownTimeoutMilliseconds = 5000
                       }))
            {
                Assert.False(session.WriteEncodedImage(
                    "telemetry/plan226d/diag-image",
                    new byte[2048],
                    "image/png",
                    RerunTimelineSnapshot.Create(1, 1)));
                Assert.False(session.WritePoints3D(
                    "telemetry/plan226d/diag-points",
                    new ThrowingPointList(64),
                    RerunTimelineSnapshot.Create(2, 2)));

                var diagnostics = session.Diagnostics;
                Assert.Equal(2, diagnostics.Dropped);
                Assert.Equal(0, diagnostics.Queued);
                Assert.Equal(0, diagnostics.Written);
                Assert.Equal(0, diagnostics.Faulted);
                Assert.Equal(0, diagnostics.QueueDepth);
                Assert.Equal(0, diagnostics.QueueBytes);
                Assert.False(string.IsNullOrWhiteSpace(diagnostics.LastError));
                session.Stop();
            }
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void StopWritesRrdFooterAndReleasesFileHandleBeforeDispose()
    {
        var path = CreateTempRrdPath("p202-normal-stop");
        var renamedPath = path + ".renamed";
        SafeFileHandle? fileHandle = null;
        try
        {
            using var session = new RerunOutputSession(
                new RerunOutputSessionOptions
                {
                    ApplicationId = "p202-normal-stop",
                    RrdPath = path,
                    ShutdownTimeoutMilliseconds = 5000
                },
                stream =>
                {
                    fileHandle = stream.SafeFileHandle;
                    return new RrdRerunBackend(new RrdWriter(stream));
                });

            Assert.True(session.IsRunning);
            Assert.NotNull(fileHandle);
            Assert.False(fileHandle!.IsClosed);
            Assert.True(session.WriteScalar(
                "telemetry/p202/scalar",
                42.5,
                RerunTimelineSnapshot.Create(1_700_000_000_000_000_010L, 1)));
            Assert.True(session.WriteTextLog(
                "logs/p202/info",
                "normal shutdown test",
                "INFO",
                RerunTimelineSnapshot.Create(1_700_000_000_000_000_011L, 2)));

            session.Stop();

            Assert.False(session.IsRunning);
            var diagnostics = session.Diagnostics;
            Assert.False(diagnostics.IsRunning);
            Assert.False(diagnostics.StopTimedOut);
            Assert.False(diagnostics.IsFaulted);
            Assert.Equal(0, diagnostics.Faulted);
            Assert.Equal(2, diagnostics.Written);

            // Cross-platform OS file handle release check before Dispose() runs.
            Assert.True(fileHandle.IsClosed);

            var inspection = RrdInspector.InspectFile(path);
            Assert.True(inspection.SawStreamFooter);
            Assert.Equal(2, inspection.ArrowMsgCount);
            Assert.True(inspection.IsReleaseEvidenceAccepted);

            File.Move(path, renamedPath);
            Assert.True(File.Exists(renamedPath));
            File.Delete(renamedPath);
            Assert.False(File.Exists(renamedPath));
        }
        finally
        {
            TryDeleteFile(path);
            TryDeleteFile(renamedPath);
        }
    }

    [Fact]
    public async Task StopTimeoutRecordsFaultAndReleasesResourcesWhenWorkerExits()
    {
        var path = CreateTempRrdPath("p202-stop-timeout");
        var renamedPath = path + ".renamed";
        using var writeEntered = new ManualResetEventSlim(false);
        using var allowWriteToComplete = new ManualResetEventSlim(false);
        using var backendShutdownCompleted = new ManualResetEventSlim(false);
        BlockingRerunBackend? blockingBackend = null;
        SafeFileHandle? fileHandle = null;
        RerunOutputSession? session = null;

        try
        {
            session = new RerunOutputSession(
                new RerunOutputSessionOptions
                {
                    ApplicationId = "p202-stop-timeout",
                    RrdPath = path,
                    ShutdownTimeoutMilliseconds = 50
                },
                stream =>
                {
                    fileHandle = stream.SafeFileHandle;
                    blockingBackend = new BlockingRerunBackend(
                        new RrdRerunBackend(new RrdWriter(stream)),
                        writeEntered,
                        allowWriteToComplete,
                        backendShutdownCompleted);
                    return blockingBackend;
                });

            Assert.True(session.WriteScalar(
                "telemetry/p202/slow-1",
                1.0,
                RerunTimelineSnapshot.Create(1_700_000_000_000_000_020L, 1)));
            Assert.True(writeEntered.Wait(TimeSpan.FromSeconds(5)), "Worker did not enter blocked Write.");

            // Queue a second item while worker is blocked so timeout exercises abandoned-queue draining too.
            Assert.True(session.WriteScalar(
                "telemetry/p202/slow-2",
                2.0,
                RerunTimelineSnapshot.Create(1_700_000_000_000_000_021L, 2)));

            session.Stop();

            Assert.False(session.IsRunning);
            var timeoutDiag = session.Diagnostics;
            Assert.False(timeoutDiag.IsRunning);
            Assert.True(timeoutDiag.StopTimedOut);
            Assert.True(timeoutDiag.IsFaulted);
            Assert.Equal(1, timeoutDiag.Faulted);
            Assert.Contains("timeout", timeoutDiag.LastError, StringComparison.OrdinalIgnoreCase);

            // Must NOT have disposed backend/fileStream concurrently while Write is still blocked.
            Assert.NotNull(blockingBackend);
            Assert.NotNull(fileHandle);
            Assert.Equal(0, blockingBackend!.ShutdownCalls);
            Assert.Equal(0, blockingBackend.DisposeCalls);
            Assert.False(backendShutdownCompleted.IsSet);
            Assert.False(fileHandle!.IsClosed);

            // Release blocked worker and verify deferred cleanup completes cleanly without concurrent-dispose faults.
            allowWriteToComplete.Set();
            await session.WorkerTask.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(backendShutdownCompleted.IsSet);
            Assert.Equal(1, blockingBackend.ShutdownCalls);
            Assert.Equal(1, blockingBackend.DisposeCalls);
            Assert.True(fileHandle.IsClosed);
            Assert.Null(blockingBackend.WriteException);

            var postExitDiag = session.Diagnostics;
            Assert.False(postExitDiag.IsRunning);
            Assert.True(postExitDiag.StopTimedOut);
            Assert.True(postExitDiag.IsFaulted);
            Assert.Equal(1, postExitDiag.Faulted);
            Assert.Equal(1, postExitDiag.Written);
            Assert.Equal(1, postExitDiag.Dropped);
            Assert.Equal(0, postExitDiag.QueueDepth);
            Assert.Equal(0, postExitDiag.QueueBytes);

            session.Dispose();

            var inspection = RrdInspector.InspectFile(path);
            Assert.True(inspection.SawStreamFooter);
            Assert.Equal(1, inspection.ArrowMsgCount);
            Assert.True(inspection.IsReleaseEvidenceAccepted);

            File.Move(path, renamedPath);
            Assert.True(File.Exists(renamedPath));
            File.Delete(renamedPath);
            Assert.False(File.Exists(renamedPath));
        }
        finally
        {
            allowWriteToComplete.Set();
            if (session != null)
            {
                session.Dispose();
                await WaitQuietlyAsync(session.WorkerTask, TimeSpan.FromSeconds(5));
            }

            TryDeleteFile(path);
            TryDeleteFile(renamedPath);
        }
    }

    [Fact]
    public void StopTimeoutStillCleansUpFileHandleAfterCallerDropsSessionReference()
    {
        var path = CreateTempRrdPath("p202-dropped-ref");
        var renamedPath = path + ".renamed";
        using var writeEntered = new ManualResetEventSlim(false);
        using var allowWriteToComplete = new ManualResetEventSlim(false);
        using var backendShutdownCompleted = new ManualResetEventSlim(false);
        using var backendDisposed = new ManualResetEventSlim(false);
        SafeFileHandle? fileHandle = null;

        try
        {
            var result = StartTimeoutAndDropSession(
                path,
                writeEntered,
                allowWriteToComplete,
                backendShutdownCompleted,
                backendDisposed);
            var backend = result.Backend;
            fileHandle = result.FileHandle;

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.Equal(0, backend.DisposeCalls);
            Assert.False(fileHandle.IsClosed);

            // Unblock worker after caller has dropped all strong references to RerunOutputSession.
            allowWriteToComplete.Set();
            Assert.True(backendShutdownCompleted.Wait(TimeSpan.FromSeconds(5)), "Deferred worker shutdown did not complete.");
            Assert.True(backendDisposed.Wait(TimeSpan.FromSeconds(5)), "Deferred backend disposal did not complete.");

            WaitUntilHandleClosed(fileHandle, TimeSpan.FromSeconds(5));
            Assert.True(fileHandle.IsClosed);

            var inspection = RrdInspector.InspectFile(path);
            Assert.True(inspection.SawStreamFooter);
            Assert.Equal(1, inspection.ArrowMsgCount);
            Assert.True(inspection.IsReleaseEvidenceAccepted);

            File.Move(path, renamedPath);
            Assert.True(File.Exists(renamedPath));
            File.Delete(renamedPath);
            Assert.False(File.Exists(renamedPath));

            Assert.Equal(1, backend.ShutdownCalls);
            Assert.Equal(1, backend.DisposeCalls);
            Assert.Null(backend.WriteException);
        }
        finally
        {
            allowWriteToComplete.Set();
            backendDisposed.Wait(TimeSpan.FromSeconds(5));
            if (fileHandle != null && !fileHandle.IsClosed)
                TryWaitUntilHandleClosed(fileHandle, TimeSpan.FromSeconds(5));
            TryDeleteFile(path);
            TryDeleteFile(renamedPath);
        }
    }

    [Fact]
    public async Task RepeatedDisposeIsIdempotentAfterNormalStopAndAfterStopTimeout()
    {
        // Case 1: normal Stop + repeated Dispose
        var normalPath = CreateTempRrdPath("p202-dispose-normal");
        try
        {
            var session = new RerunOutputSession(
                new RerunOutputSessionOptions
                {
                    ApplicationId = "p202-dispose-normal",
                    RrdPath = normalPath,
                    ShutdownTimeoutMilliseconds = 5000
                });
            Assert.True(session.WriteScalar("telemetry/p202/d", 1.0, RerunTimelineSnapshot.Create(1, 1)));
            session.Stop();
            session.Dispose();
            session.Dispose();
            session.Dispose();
            Assert.False(session.IsRunning);
            Assert.False(session.Diagnostics.IsFaulted);
        }
        finally
        {
            TryDeleteFile(normalPath);
        }

        // Case 2: Stop timeout + repeated Dispose while worker is still blocked + Dispose after worker exits
        var timeoutPath = CreateTempRrdPath("p202-dispose-timeout");
        var renamedPath = timeoutPath + ".renamed";
        using var writeEntered = new ManualResetEventSlim(false);
        using var allowWriteToComplete = new ManualResetEventSlim(false);
        using var backendShutdownCompleted = new ManualResetEventSlim(false);
        BlockingRerunBackend? blockingBackend = null;
        RerunOutputSession? timeoutSession = null;

        try
        {
            timeoutSession = new RerunOutputSession(
                new RerunOutputSessionOptions
                {
                    ApplicationId = "p202-dispose-timeout",
                    RrdPath = timeoutPath,
                    ShutdownTimeoutMilliseconds = 50
                },
                stream =>
                {
                    blockingBackend = new BlockingRerunBackend(
                        new RrdRerunBackend(new RrdWriter(stream)),
                        writeEntered,
                        allowWriteToComplete,
                        backendShutdownCompleted);
                    return blockingBackend;
                });

            Assert.True(timeoutSession.WriteScalar("telemetry/p202/dt", 2.0, RerunTimelineSnapshot.Create(2, 2)));
            Assert.True(writeEntered.Wait(TimeSpan.FromSeconds(5)));

            timeoutSession.Stop();
            timeoutSession.Dispose();
            timeoutSession.Dispose();
            timeoutSession.Dispose();

            Assert.False(timeoutSession.IsRunning);
            Assert.True(timeoutSession.Diagnostics.StopTimedOut);
            Assert.True(timeoutSession.Diagnostics.IsFaulted);
            Assert.NotNull(blockingBackend);
            Assert.Equal(0, blockingBackend!.DisposeCalls);

            allowWriteToComplete.Set();
            await timeoutSession.WorkerTask.WaitAsync(TimeSpan.FromSeconds(5));

            timeoutSession.Dispose();
            timeoutSession.Stop();

            Assert.Equal(1, blockingBackend.ShutdownCalls);
            Assert.Equal(1, blockingBackend.DisposeCalls);
            Assert.Null(blockingBackend.WriteException);

            File.Move(timeoutPath, renamedPath);
            File.Delete(renamedPath);
        }
        finally
        {
            allowWriteToComplete.Set();
            if (timeoutSession != null)
            {
                timeoutSession.Dispose();
                await WaitQuietlyAsync(timeoutSession.WorkerTask, TimeSpan.FromSeconds(5));
            }

            TryDeleteFile(timeoutPath);
            TryDeleteFile(renamedPath);
        }
    }

    [Fact]
    public async Task ConcurrentStopAndDisposePublishSingleTimeoutFault()
    {
        var path = CreateTempRrdPath("p202-concurrent-stop");
        var renamedPath = path + ".renamed";
        using var writeEntered = new ManualResetEventSlim(false);
        using var allowWriteToComplete = new ManualResetEventSlim(false);
        using var backendShutdownCompleted = new ManualResetEventSlim(false);
        using var startBarrier = new ManualResetEventSlim(false);
        using var stopObserver = new CancellationTokenSource();
        BlockingRerunBackend? blockingBackend = null;
        SafeFileHandle? fileHandle = null;
        RerunOutputSession? session = null;
        Task? observerTask = null;
        Task[]? callers = null;

        try
        {
            session = new RerunOutputSession(
                new RerunOutputSessionOptions
                {
                    ApplicationId = "p202-concurrent-stop",
                    RrdPath = path,
                    ShutdownTimeoutMilliseconds = 60
                },
                stream =>
                {
                    fileHandle = stream.SafeFileHandle;
                    blockingBackend = new BlockingRerunBackend(
                        new RrdRerunBackend(new RrdWriter(stream)),
                        writeEntered,
                        allowWriteToComplete,
                        backendShutdownCompleted);
                    return blockingBackend;
                });

            Assert.True(session.WriteScalar("telemetry/p202/concurrent", 7.0, RerunTimelineSnapshot.Create(7, 7)));
            Assert.True(writeEntered.Wait(TimeSpan.FromSeconds(5)));

            // Continuously sample Diagnostics across the timeout publication window to verify atomicity.
            var sawInconsistentSnapshot = 0;
            observerTask = Task.Run(() =>
            {
                while (!stopObserver.IsCancellationRequested)
                {
                    var d = session.Diagnostics;
                    if (d.StopTimedOut
                        && (d.Faulted != 1
                            || !d.IsFaulted
                            || d.IsRunning
                            || string.IsNullOrWhiteSpace(d.LastError)))
                    {
                        Interlocked.Exchange(ref sawInconsistentSnapshot, 1);
                    }
                }
            });

            callers = new Task[6];
            for (var index = 0; index < callers.Length; index++)
            {
                var callDispose = (index % 2) == 1;
                callers[index] = Task.Run(() =>
                {
                    startBarrier.Wait(TimeSpan.FromSeconds(5));
                    if (callDispose)
                        session.Dispose();
                    else
                        session.Stop();

                    // Every caller returning after timeout must already see the complete published fault.
                    var d = session.Diagnostics;
                    Assert.False(d.IsRunning);
                    Assert.True(d.StopTimedOut);
                    Assert.True(d.IsFaulted);
                    Assert.Equal(1, d.Faulted);
                    Assert.Contains("timeout", d.LastError, StringComparison.OrdinalIgnoreCase);
                });
            }

            startBarrier.Set();
            await Task.WhenAll(callers).WaitAsync(TimeSpan.FromSeconds(5));
            stopObserver.Cancel();
            await observerTask.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(0, Volatile.Read(ref sawInconsistentSnapshot));
            Assert.NotNull(blockingBackend);
            Assert.NotNull(fileHandle);
            Assert.Equal(0, blockingBackend!.DisposeCalls);
            Assert.False(fileHandle!.IsClosed);

            allowWriteToComplete.Set();
            await session.WorkerTask.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(1, blockingBackend.ShutdownCalls);
            Assert.Equal(1, blockingBackend.DisposeCalls);
            Assert.True(fileHandle.IsClosed);
            Assert.Null(blockingBackend.WriteException);
            Assert.Equal(1, session.Diagnostics.Faulted);

            var inspection = RrdInspector.InspectFile(path);
            Assert.True(inspection.SawStreamFooter);
            Assert.Equal(1, inspection.ArrowMsgCount);

            File.Move(path, renamedPath);
            File.Delete(renamedPath);
        }
        finally
        {
            stopObserver.Cancel();
            startBarrier.Set();
            allowWriteToComplete.Set();
            if (callers != null)
                await WaitQuietlyAsync(Task.WhenAll(callers), TimeSpan.FromSeconds(5));
            if (observerTask != null)
                await WaitQuietlyAsync(observerTask, TimeSpan.FromSeconds(5));
            if (session != null)
            {
                session.Dispose();
                await WaitQuietlyAsync(session.WorkerTask, TimeSpan.FromSeconds(5));
            }

            TryDeleteFile(path);
            TryDeleteFile(renamedPath);
        }
    }

    [Fact]
    public async Task WritesAfterStopAndAfterStopTimeoutAreRejected()
    {
        var path = CreateTempRrdPath("p202-reject-after-timeout");
        using var writeEntered = new ManualResetEventSlim(false);
        using var allowWriteToComplete = new ManualResetEventSlim(false);
        using var backendShutdownCompleted = new ManualResetEventSlim(false);
        RerunOutputSession? session = null;

        try
        {
            session = new RerunOutputSession(
                new RerunOutputSessionOptions
                {
                    ApplicationId = "p202-reject-after-timeout",
                    RrdPath = path,
                    ShutdownTimeoutMilliseconds = 50
                },
                stream => new BlockingRerunBackend(
                    new RrdRerunBackend(new RrdWriter(stream)),
                    writeEntered,
                    allowWriteToComplete,
                    backendShutdownCompleted));

            Assert.True(session.WriteScalar("telemetry/p202/init", 1.0, RerunTimelineSnapshot.Create(1, 1)));
            Assert.True(writeEntered.Wait(TimeSpan.FromSeconds(5)));

            session.Stop();
            Assert.False(session.IsRunning);
            Assert.True(session.Diagnostics.StopTimedOut);

            var snapshot = RerunTimelineSnapshot.Create(10, 10);
            var points = new ThrowingPointList(8);
            Assert.False(session.WriteScalar("telemetry/p202/s", 1.0, snapshot));
            Assert.False(session.WriteTextLog("telemetry/p202/t", "msg", "INFO", snapshot));
            Assert.False(session.WriteTransform3D("telemetry/p202/x", 0, 0, 0, 0, 0, 0, 1, snapshot));
            Assert.False(session.WriteEncodedImage("telemetry/p202/i", ValidOneByOnePng, "image/png", snapshot));
            Assert.False(session.WritePoints3D("telemetry/p202/p", points, snapshot));

            Assert.Equal(0, points.IndexerCalls);
            Assert.Equal(0, points.EnumeratorCalls);
            Assert.Equal(1, session.Diagnostics.Queued);
            Assert.Equal(5, session.Diagnostics.Dropped);

            allowWriteToComplete.Set();
            await session.WorkerTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            allowWriteToComplete.Set();
            if (session != null)
            {
                session.Dispose();
                await WaitQuietlyAsync(session.WorkerTask, TimeSpan.FromSeconds(5));
            }

            TryDeleteFile(path);
        }
    }

    [Fact]
    public void ConstructorFailureReleasesFileHandleAndIsIdempotentOnDispose()
    {
        var path = CreateTempRrdPath("p202-ctor-failure");
        var renamedPath = path + ".renamed";
        SafeFileHandle? fileHandle = null;
        try
        {
            using var session = new RerunOutputSession(
                new RerunOutputSessionOptions
                {
                    ApplicationId = "p202-ctor-failure",
                    RrdPath = path,
                    ShutdownTimeoutMilliseconds = 5000
                },
                stream =>
                {
                    fileHandle = stream.SafeFileHandle;
                    throw new IOException("Simulated backend initialization failure.");
                });

            Assert.False(session.IsRunning);
            Assert.True(session.Diagnostics.IsFaulted);
            Assert.Equal(1, session.Diagnostics.Faulted);
            Assert.Contains("Simulated backend initialization failure", session.Diagnostics.LastError);
            Assert.NotNull(fileHandle);
            Assert.True(fileHandle!.IsClosed);

            session.Stop();
            session.Dispose();
            session.Dispose();

            File.Move(path, renamedPath);
            File.Delete(renamedPath);
        }
        finally
        {
            TryDeleteFile(path);
            TryDeleteFile(renamedPath);
        }
    }

    [Fact]
    public void Lz4CompressedSessionWritesValidRrdAndReleasesFileHandle()
    {
        var path = CreateTempRrdPath("p202-lz4-shared-deps");
        var renamedPath = path + ".renamed";
        SafeFileHandle? fileHandle = null;
        try
        {
            using (var session = new RerunOutputSession(
                       new RerunOutputSessionOptions
                       {
                           ApplicationId = "p202-lz4-shared-deps",
                           RrdPath = path,
                           RecordingCompression = RerunRecordingCompression.Lz4,
                           ShutdownTimeoutMilliseconds = 5000
                       },
                       stream =>
                       {
                           fileHandle = stream.SafeFileHandle;
                           return new RrdRerunBackend(new RrdWriter(stream));
                       }))
            {
                var snapshot = RerunTimelineSnapshot.Create(1_700_000_000_000_000_030L, 1);
                Assert.True(session.WriteScalar("telemetry/p202/lz4/scalar", 3.14, snapshot));
                Assert.True(session.WritePoints3D(
                    "telemetry/p202/lz4/points",
                    new[] { new RerunPoint3DValue(1f, 2f, 3f, 0xFF00FF00u, 0.05f) },
                    snapshot));
                session.Stop();
                Assert.False(session.IsRunning);
                Assert.False(session.Diagnostics.IsFaulted);
                Assert.Equal(2, session.Diagnostics.Written);
                Assert.NotNull(fileHandle);
                Assert.True(fileHandle!.IsClosed);
            }

            var inspection = RrdInspector.InspectFile(path);
            Assert.True(inspection.SawStreamFooter);
            Assert.Equal(2, inspection.ArrowMsgCount);
            Assert.True(inspection.IsReleaseEvidenceAccepted);

            File.Move(path, renamedPath);
            Assert.True(File.Exists(renamedPath));
            File.Delete(renamedPath);
            Assert.False(File.Exists(renamedPath));
        }
        finally
        {
            TryDeleteFile(path);
            TryDeleteFile(renamedPath);
        }
    }

    private static async Task WaitQuietlyAsync(Task task, TimeSpan timeout)
    {
        try
        {
            await task.WaitAsync(timeout);
        }
        catch
        {
        }
    }

    private static void TryWaitUntilHandleClosed(SafeFileHandle handle, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!handle.IsClosed && DateTime.UtcNow < deadline)
            Thread.Sleep(10);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (BlockingRerunBackend Backend, SafeFileHandle FileHandle) StartTimeoutAndDropSession(
        string path,
        ManualResetEventSlim writeEntered,
        ManualResetEventSlim allowWriteToComplete,
        ManualResetEventSlim backendShutdownCompleted,
        ManualResetEventSlim backendDisposed)
    {
        BlockingRerunBackend? backend = null;
        SafeFileHandle? fileHandle = null;
        var session = new RerunOutputSession(
            new RerunOutputSessionOptions
            {
                ApplicationId = "p202-dropped-ref",
                RrdPath = path,
                ShutdownTimeoutMilliseconds = 50
            },
            stream =>
            {
                fileHandle = stream.SafeFileHandle;
                backend = new BlockingRerunBackend(
                    new RrdRerunBackend(new RrdWriter(stream)),
                    writeEntered,
                    allowWriteToComplete,
                    backendShutdownCompleted,
                    backendDisposed);
                return backend;
            });

        Assert.True(session.WriteScalar("telemetry/p202/dropped-ref", 9.0, RerunTimelineSnapshot.Create(9, 9)));
        Assert.True(writeEntered.Wait(TimeSpan.FromSeconds(5)));

        session.Stop();
        Assert.True(session.Diagnostics.StopTimedOut);
        Assert.True(session.Diagnostics.IsFaulted);
        session.Dispose();
        return (backend!, fileHandle!);
    }

    private static void WaitUntilHandleClosed(SafeFileHandle handle, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!handle.IsClosed && DateTime.UtcNow < deadline)
            Thread.Sleep(10);

        if (!handle.IsClosed)
        {
            throw new TimeoutException(
                $"RRD file handle remained open past {timeout.TotalMilliseconds:0} ms.");
        }
    }

    private static string CreateTempRrdPath(string prefix)
    {
        return Path.Combine(
            Path.GetTempPath(),
            $"unity2rerun-{prefix}-{Guid.NewGuid():N}.rrd");
    }

    private static void TryDeleteFile(string path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
            return;
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
    }

    private sealed class BlockingRerunBackend : IRerunBackend, IDisposable
    {
        private readonly IRerunBackend _inner;
        private readonly ManualResetEventSlim _writeEntered;
        private readonly ManualResetEventSlim _allowWriteToComplete;
        private readonly ManualResetEventSlim _shutdownCompleted;
        private readonly ManualResetEventSlim? _disposed;
        private int _blockFirstArrowWrite;
        private int _shutdownCalls;
        private int _disposeCalls;

        public BlockingRerunBackend(
            IRerunBackend inner,
            ManualResetEventSlim writeEntered,
            ManualResetEventSlim allowWriteToComplete,
            ManualResetEventSlim shutdownCompleted,
            ManualResetEventSlim? disposed = null)
        {
            _inner = inner;
            _writeEntered = writeEntered;
            _allowWriteToComplete = allowWriteToComplete;
            _shutdownCompleted = shutdownCompleted;
            _disposed = disposed;
        }

        public int ShutdownCalls => Volatile.Read(ref _shutdownCalls);
        public int DisposeCalls => Volatile.Read(ref _disposeCalls);
        public Exception? WriteException { get; private set; }

        public void Initialize(RerunRuntime runtime) => _inner.Initialize(runtime);

        public void Write(EncodedRerunMessage message)
        {
            if (message.RrdKind == RrdConstants.MsgKindArrowMsg
                && Interlocked.Exchange(ref _blockFirstArrowWrite, 1) == 0)
            {
                _writeEntered.Set();
                _allowWriteToComplete.Wait(TimeSpan.FromSeconds(10));
            }

            try
            {
                _inner.Write(message);
            }
            catch (Exception ex)
            {
                WriteException = ex;
                throw;
            }
        }

        public void Flush() => _inner.Flush();

        public void Shutdown()
        {
            Interlocked.Increment(ref _shutdownCalls);
            try
            {
                _inner.Shutdown();
            }
            finally
            {
                _shutdownCompleted.Set();
            }
        }

        public void Dispose()
        {
            Interlocked.Increment(ref _disposeCalls);
            _disposed?.Set();
        }
    }

    private static List<RecordBatch> ReadArrowBatchesFromRrd(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var dataEnd = bytes.Length >= RrdConstants.StreamFooterFixedSize
            && bytes[bytes.Length - RrdConstants.StreamFooterStaticPartSize] == (byte)'R'
            && bytes[bytes.Length - RrdConstants.StreamFooterStaticPartSize + 1] == (byte)'R'
            && bytes[bytes.Length - RrdConstants.StreamFooterStaticPartSize + 2] == (byte)'F'
            && bytes[bytes.Length - RrdConstants.StreamFooterStaticPartSize + 3] == (byte)'2'
            ? bytes.Length - RrdConstants.StreamFooterFixedSize
            : bytes.Length;

        var batches = new List<RecordBatch>();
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
            if (kind != RrdConstants.MsgKindArrowMsg)
                continue;

            var arrowMsg = RerunLogMsg.ArrowMsg.Parser.ParseFrom(payload);
            using var stream = new MemoryStream(arrowMsg.Payload.ToByteArray());
            using var reader = new ArrowStreamReader(stream);
            var batch = reader.ReadNextRecordBatch();
            if (batch != null)
                batches.Add(batch);
        }

        return batches;
    }

    private sealed class ThrowingPointList : IReadOnlyList<RerunPoint3DValue>
    {
        public ThrowingPointList(int count)
        {
            Count = count;
        }

        public int Count { get; }

        public int IndexerCalls { get; private set; }

        public int EnumeratorCalls { get; private set; }

        public RerunPoint3DValue this[int index]
        {
            get
            {
                IndexerCalls++;
                throw new InvalidOperationException("Point data must not be read after rejection.");
            }
        }

        public IEnumerator<RerunPoint3DValue> GetEnumerator()
        {
            EnumeratorCalls++;
            throw new InvalidOperationException("Point data must not be enumerated after rejection.");
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
