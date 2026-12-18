// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>
    /// Verifies that real MCAP metadata stream write failures during parameter updates are isolated,
    /// permanently fault the recorder cleanly, and release stream handles before directory cleanup.
    /// </summary>
    public sealed class McapParameterWriteFailureContractTests
    {
        [Fact]
        public void McapMetadataWriteIoExceptionIsIsolatedFromParameterUpdateAndFaultsRecorderCleanly()
        {
            var logger = new RecordingLogger();
            var clock = new FixedIncrementClock();
            var parameters = new FoxgloveParameterStore(logger);
            var faultStream = new FaultInjectingMemoryStream();

            using var session = new FoxgloveSession("plan230-io", new NoopTransport(), clock, logger: logger);
            using var controller = new RecordingController(
                logger,
                clock,
                schemaRegistry: null,
                openRecordingStream: _ => faultStream);

            parameters.Register("/plan230/gain", 1, "number", writable: true);
            controller.Enable("memory://parameters-io-failure.mcap");
            controller.AttachToSession(parameters, session);

            Assert.True(faultStream.WriteCalls > 0);
            Assert.Equal(0, faultStream.FailedWriteAttempts);

            faultStream.FailWrites = true;
            Assert.True(parameters.TrySetFromClient("/plan230/gain", new JValue(7)));

            Assert.Equal(1, faultStream.FailedWriteAttempts);
            Assert.Equal(7, ReadRecordedParameterInt(parameters, "/plan230/gain"));
            Assert.Contains(
                logger.Errors,
                error => error.Contains("Metadata write failed", StringComparison.Ordinal)
                    && error.Contains("simulated MCAP metadata I/O failure", StringComparison.Ordinal));
            Assert.Contains(
                logger.Warnings,
                warning => warning.Contains("parameter metadata write failed", StringComparison.Ordinal)
                    && warning.Contains("simulated MCAP metadata I/O failure", StringComparison.Ordinal));

            var warningsAfterFailure = logger.Warnings.Count;
            faultStream.FailWrites = false;
            var writeCallsAfterFailure = faultStream.WriteCalls;

            Assert.True(parameters.TrySetFromClient("/plan230/gain", new JValue(8)));

            Assert.Equal(8, ReadRecordedParameterInt(parameters, "/plan230/gain"));
            Assert.Equal(writeCallsAfterFailure, faultStream.WriteCalls);
            Assert.Equal(warningsAfterFailure, logger.Warnings.Count);

            controller.DetachFromSession();
            Assert.True(faultStream.IsDisposed);

            var mcapBytes = faultStream.SnapshotBytes();
            using var verifyStream = new MemoryStream(mcapBytes, writable: false);
            using var reader = new McapIndexedReader(verifyStream, leaveOpen: false);
            Assert.Contains(
                reader.MetadataIndexes,
                index => index.Name == "foxglove.parameters.snapshot");
            Assert.DoesNotContain(
                reader.MetadataIndexes,
                index => index.Name == "foxglove.parameters");
        }

        [Fact]
        public void DisposingControllerBeforeTempDirectoryCleanupReleasesFileHandleAfterMetadataWriteFailure()
        {
            var directory = Path.Combine(
                Path.GetTempPath(),
                "plan230-mcap-io-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "parameters-io.mcap");
            var logger = new RecordingLogger();
            var clock = new FixedIncrementClock();
            var parameters = new FoxgloveParameterStore(logger);
            FaultInjectingWrapperStream wrappedFileStream = null;

            try
            {
                using (var session = new FoxgloveSession("plan230-io-file", new NoopTransport(), clock, logger: logger))
                using (var controller = new RecordingController(
                    logger,
                    clock,
                    schemaRegistry: null,
                    openRecordingStream: targetPath =>
                    {
                        wrappedFileStream = new FaultInjectingWrapperStream(
                            new FileStream(targetPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None));
                        return wrappedFileStream;
                    }))
                {
                    parameters.Register("/plan230/gain", 1, "number", writable: true);
                    controller.Enable(path);
                    controller.AttachToSession(parameters, session);
                    Assert.NotNull(wrappedFileStream);

                    wrappedFileStream.FailWrites = true;
                    Assert.True(parameters.TrySetFromClient("/plan230/gain", new JValue(9)));
                    Assert.Equal(1, wrappedFileStream.FailedWriteAttempts);

                    wrappedFileStream.FailWrites = false;
                }

                Assert.NotNull(wrappedFileStream);
                Assert.True(wrappedFileStream.IsDisposed);
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }

            Assert.False(Directory.Exists(directory));
        }

        private static int ReadRecordedParameterInt(FoxgloveParameterStore parameters, string name)
        {
            var wire = parameters.GetAllWireParameters()
                .Single(parameter => string.Equals(parameter.Name, name, StringComparison.Ordinal));
            return Convert.ToInt32(wire.Value);
        }

        private sealed class FixedIncrementClock : IFoxgloveClock
        {
            private ulong _ticks;
            public ulong NowNs => ++_ticks * 100UL;
        }

        private sealed class RecordingLogger : IFoxgloveLogger
        {
            public List<string> Warnings { get; } = new List<string>();
            public List<string> Errors { get; } = new List<string>();
            public void LogWarning(string message) => Warnings.Add(message ?? string.Empty);
            public void LogError(string message) => Errors.Add(message ?? string.Empty);
        }

        private sealed class FaultInjectingMemoryStream : Stream
        {
            private readonly MemoryStream _inner = new MemoryStream();

            public bool FailWrites { get; set; }
            public int WriteCalls { get; private set; }
            public int FailedWriteAttempts { get; private set; }
            public bool IsDisposed { get; private set; }

            public byte[] SnapshotBytes() => _inner.ToArray();

            public override bool CanRead => _inner.CanRead;
            public override bool CanSeek => _inner.CanSeek;
            public override bool CanWrite => _inner.CanWrite;
            public override long Length => _inner.Length;

            public override long Position
            {
                get => _inner.Position;
                set => _inner.Position = value;
            }

            public override void Flush() => _inner.Flush();

            public override int Read(byte[] buffer, int offset, int count)
                => _inner.Read(buffer, offset, count);

            public override long Seek(long offset, SeekOrigin origin)
                => _inner.Seek(offset, origin);

            public override void SetLength(long value)
                => _inner.SetLength(value);

            public override void Write(byte[] buffer, int offset, int count)
            {
                WriteCalls++;
                if (FailWrites)
                {
                    FailedWriteAttempts++;
                    throw new IOException("simulated MCAP metadata I/O failure");
                }

                _inner.Write(buffer, offset, count);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    IsDisposed = true;
                    _inner.Dispose();
                }

                base.Dispose(disposing);
            }
        }

        private sealed class FaultInjectingWrapperStream : Stream
        {
            private readonly Stream _inner;

            public FaultInjectingWrapperStream(Stream inner)
            {
                _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            }

            public bool FailWrites { get; set; }
            public int FailedWriteAttempts { get; private set; }
            public bool IsDisposed { get; private set; }

            public override bool CanRead => _inner.CanRead;
            public override bool CanSeek => _inner.CanSeek;
            public override bool CanWrite => _inner.CanWrite;
            public override long Length => _inner.Length;

            public override long Position
            {
                get => _inner.Position;
                set => _inner.Position = value;
            }

            public override void Flush() => _inner.Flush();

            public override int Read(byte[] buffer, int offset, int count)
                => _inner.Read(buffer, offset, count);

            public override long Seek(long offset, SeekOrigin origin)
                => _inner.Seek(offset, origin);

            public override void SetLength(long value)
                => _inner.SetLength(value);

            public override void Write(byte[] buffer, int offset, int count)
            {
                if (FailWrites)
                {
                    FailedWriteAttempts++;
                    throw new IOException("simulated MCAP file metadata I/O failure");
                }

                _inner.Write(buffer, offset, count);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    IsDisposed = true;
                    _inner.Dispose();
                }

                base.Dispose(disposing);
            }
        }

        private sealed class NoopTransport : IFoxgloveTransport
        {
            public bool IsRunning => false;
            public event Action<uint> OnClientConnected { add { } remove { } }
            public event Action<uint> OnClientDisconnected { add { } remove { } }
            public event Action<uint, string> OnTextReceived { add { } remove { } }
            public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
            public void Start(string host, int port) { }
            public void Stop() { }
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
            public void SendText(uint clientId, string json) { }
            public void SendBinary(uint clientId, byte[] data) { }
            public void Dispose() { }
        }
    }
}
