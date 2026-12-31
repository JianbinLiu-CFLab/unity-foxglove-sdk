// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core
// Purpose: Runtime behavior tests for registries, parameter cloning, logger formatting, and monotonic time.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    public sealed class CoreRegistryBehaviorTests
    {
        [Fact]
        public void SubscriptionRegistryCopiesAndRemovesWithoutAllocatingHashSets()
        {
            var registry = new SubscriptionRegistry();
            registry.AddSubscription(1, 10, 100);
            registry.AddSubscription(2, 20, 100);
            registry.AddSubscription(2, 21, 200);

            var scratch = new List<(uint clientId, uint subscriptionId)>(4);
            registry.CopySubscribersForChannel(100, scratch);
            Assert.Equal(2, scratch.Count);
            Assert.Contains((1U, 10U), scratch);
            Assert.Contains((2U, 20U), scratch);

            var beforeCopy = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 64; i++)
                registry.CopySubscribersForChannel(100, scratch);
            var copyAllocated = GC.GetAllocatedBytesForCurrentThread() - beforeCopy;
            Assert.Equal(0L, copyAllocated);

            Assert.Equal(2, registry.GetSubscribersForChannel(100).Count);
            registry.RemoveChannel(100);
            registry.CopySubscribersForChannel(100, scratch);
            Assert.Empty(scratch);

            registry.CopySubscribersForChannel(200, scratch);
            var remaining = Assert.Single(scratch);
            Assert.Equal((2U, 21U), remaining);
        }

        [Fact]
        public void ServiceRegistryDrainsCompletedAndCopiesPendingWithoutAllocation()
        {
            var registry = new FoxgloveServiceRegistry();
            var rawBinary = new byte[] { 0xFF, 0xFE, 0x00, 0x80, 0x01 };
            var serviceId = registry.Register(
                new ServiceDescriptor { Name = "raw.echo", Type = "raw.Echo" });

            Assert.True(registry.TryEnqueue(serviceId, 42, 1, "raw", rawBinary, null, out _, out var err), err);

            var pendingScratch = new List<FoxgloveServiceCall>(4);
            var completedScratch = new List<FoxgloveServiceCall>(4);
            pendingScratch.Add(new FoxgloveServiceCall { CallId = 999 });
            registry.CopyPendingCallsTo(pendingScratch);
            var call = Assert.Single(pendingScratch);
            Assert.Equal(42U, call.CallId);
            Assert.Equal(rawBinary, call.Payload);

            var beforeCopy = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 32; i++)
                registry.CopyPendingCallsToInternal(pendingScratch);
            Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeCopy);

            registry.CompleteResponse(1, 42, "raw", rawBinary);
            completedScratch.Add(new FoxgloveServiceCall { CallId = 888 });
            registry.DrainCompletedTo(completedScratch);
            var completed = Assert.Single(completedScratch);
            Assert.Equal(42U, completed.CallId);
            Assert.Equal(rawBinary, completed.Payload);

            var beforeEmptyDrain = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 32; i++)
                registry.DrainCompletedTo(completedScratch);
            Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeEmptyDrain);
        }

        [Fact]
        public void AssetRegistryResolvesLongestPrefixAndReadsWithinLimit()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "terun-asset-reg-" + Guid.NewGuid().ToString("N"));
            var nestedDir = Path.Combine(tempRoot, "base", "nested");
            var separateNestedRoot = Path.Combine(tempRoot, "override");
            Directory.CreateDirectory(nestedDir);
            Directory.CreateDirectory(separateNestedRoot);
            try
            {
                var baseFile = Path.Combine(nestedDir, "mesh.bin");
                var overrideFile = Path.Combine(separateNestedRoot, "mesh.bin");
                File.WriteAllBytes(baseFile, new byte[] { 1, 2, 3 });
                File.WriteAllBytes(overrideFile, new byte[] { 9, 8, 7, 6 });

                var registry = new FoxgloveAssetRegistry();
                registry.RegisterRoot("package://demo/", Path.Combine(tempRoot, "base"), maxBytes: 1024);
                registry.RegisterRoot("package://demo/nested/", separateNestedRoot, maxBytes: 1024);

                Assert.True(registry.TryResolve(
                    "package://demo/nested/mesh.bin",
                    out var resolvedPath,
                    out var error), error);
                Assert.Equal(Path.GetFullPath(overrideFile), resolvedPath);

                Assert.True(registry.TryRead("package://demo/nested/mesh.bin", out var bytes, out var readError), readError);
                Assert.Equal(new byte[] { 9, 8, 7, 6 }, bytes);
            }
            finally
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
        }

        [Fact]
        public void ConnectionGraphRegistryClearsDestinationAndSnapshotsWithoutLinq()
        {
            var graph = new ConnectionGraphRegistry();
            graph.SetPublishedTopic("/telemetry", "unity");
            graph.SubscribeAndGetSnapshot(10);
            graph.SubscribeAndGetSnapshot(20);

            var scratch = new List<uint> { 999 };
            graph.CopySubscribersTo(scratch);
            Assert.Equal(2, scratch.Count);
            Assert.Contains(10U, scratch);
            Assert.Contains(20U, scratch);

            var snapshot = graph.GetSnapshot();
            Assert.Contains(snapshot.PublishedTopics, entry => entry.Name == "/telemetry");

            var transport = new RecordingTransport();
            var handler = new SessionGraphHandler(transport, new NullLogger(), () => null);
            handler.Subscribe(10);
            var initialSends = transport.TextMessages.Count;
            handler.SetUnityPublishedTopic("/odom");
            handler.BroadcastUpdate();
            Assert.Equal(initialSends + 1, transport.TextMessages.Count);
        }

        [Fact]
        public void GraphMetadataFlushRecordsSnapshotWithoutExtraClientSends()
        {
            var path = Path.Combine(Path.GetTempPath(), "terun-graph-metadata-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                var transport = new RecordingTransport();
                using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
                using (var recorder = new McapRecorder(stream))
                {
                    var handler = new SessionGraphHandler(transport, new NullLogger(), () => recorder);
                    handler.SetUnityPublishedTopic("/odom");
                    handler.BroadcastUpdate();
                    Assert.Empty(transport.TextMessages);

                    handler.Subscribe(10);
                    transport.TextMessages.Clear();
                    handler.SetUnityPublishedTopic("/imu");
                    handler.BroadcastUpdate();
                    var sent = Assert.Single(transport.TextMessages);
                    Assert.Equal(10U, sent.ClientId);
                    recorder.Close();
                }

                using var reader = McapIndexedReader.OpenRead(path);
                var graphIndexes = reader.MetadataIndexes.Where(index => index.Name == "foxglove.connection_graph").ToArray();
                Assert.Equal(2, graphIndexes.Length);
                Assert.True(reader.ReadMetadata(graphIndexes[1]).Metadata.TryGetValue("value", out var latest));
                Assert.Contains("/imu", latest, StringComparison.Ordinal);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [LinuxFifoFact]
        public void AssetRegistryDoesNotHoldItsLockWhileAnAssetReadBlocks()
        {
            var root = Path.Combine(Path.GetTempPath(), "terun-asset-fifo-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var fifo = Path.Combine(root, "stream.bin");
            Assert.Equal(0, MkFifo(fifo, 384));

            var registry = new FoxgloveAssetRegistry();
            registry.RegisterRoot("package://fifo/", root, maxBytes: 1024);
            Exception readerError = null;
            var reader = new Thread(() =>
            {
                try
                {
                    registry.TryRead("package://fifo/stream.bin", out _, out _);
                }
                catch (Exception ex)
                {
                    readerError = ex;
                }
            })
            { IsBackground = true };
            reader.Start();
            try
            {
                Thread.Sleep(500);
                Assert.True(reader.IsAlive, "The asset read did not block on the FIFO open.");

                var probe = Task.Run(() => registry.HasRoots);
                Assert.True(probe.Wait(TimeSpan.FromSeconds(2)), "Registry lock stayed held while an asset read was blocked.");
                Assert.True(probe.Result);
                var register = Task.Run(() => registry.RegisterRoot("package://other/", root));
                Assert.True(register.Wait(TimeSpan.FromSeconds(2)), "RegisterRoot waited on a blocked asset read.");
            }
            finally
            {
                using (new FileStream(fifo, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
                    reader.Join(TimeSpan.FromSeconds(5));
                Directory.Delete(root, recursive: true);
            }

            Assert.False(reader.IsAlive);
            Assert.Null(readerError);
        }

        [Fact]
        public void ParameterStoreDeepClonesNormalizedValuesAndReturnsFilteredWireList()
        {
            var store = new FoxgloveParameterStore();
            var sourceArray = new JArray(1, 2, 3);
            store.Register("gains", sourceArray, "number[]", writable: true);
            sourceArray.Add(99);

            var wire = store.GetWireParameters(new[] { "gains", "missing" });
            var parameter = Assert.Single(wire);
            Assert.Equal("gains", parameter.Name);
            var stored = Assert.IsType<JArray>(parameter.Value);
            Assert.Equal(3, stored.Count);

            var updated = new JArray(4, 5);
            Assert.True(store.TrySetFromClient("gains", updated));
            updated.Add(100);
            var reread = Assert.Single(store.GetWireParameters(new[] { "gains" }));
            Assert.Equal(2, Assert.IsType<JArray>(reread.Value).Count);

            var floatArray = new JArray(1.5, 2.5);
            store.Register("weights", floatArray, "float64_array", writable: true);
            floatArray.Add(3.5);
            var weights = Assert.Single(store.GetWireParameters(new[] { "weights" }));
            Assert.Equal(2, Assert.IsType<JArray>(weights.Value).Count);
        }

        [Fact]
        public void ConsoleLoggerFormatsWarningAndErrorPrefixes()
        {
            var originalErr = Console.Error;
            using var writer = new StringWriter();
            Console.SetError(writer);
            try
            {
                IFoxgloveLogger logger = new ConsoleLogger();
                logger.LogWarning("low battery");
                logger.LogError("link lost");
            }
            finally
            {
                Console.SetError(originalErr);
            }

            var output = writer.ToString();
            Assert.Contains("[Foxglove][Warning] low battery", output, StringComparison.Ordinal);
            Assert.Contains("[Foxglove][Error] link lost", output, StringComparison.Ordinal);
        }

        [Fact]
        public void TimeUtilNowUnixTimeNsIsMonotonicAndPositive()
        {
            var prev = FoxgloveTimeUtil.NowUnixTimeNs();
            Assert.True(prev > 0UL);
            for (var i = 0; i < 64; i++)
            {
                var next = FoxgloveTimeUtil.NowUnixTimeNs();
                Assert.True(next >= prev, $"Expected monotonic timestamp: {next} < {prev}");
                prev = next;
            }
        }

        [Fact]
        public void RuntimeStartRollsBackSessionOnTransportStartFailure()
        {
            var transport = new FailingStartTransport();
            using var runtime = new FoxgloveRuntime(
                transport,
                new SystemClock(),
                new DefaultSchemaRegistry(),
                new NullLogger());

            var ex = Assert.Throws<InvalidOperationException>(() => runtime.Start("rollback-test", "127.0.0.1", 0));
            Assert.Equal("transport-start-failed", ex.Message);
            Assert.Null(runtime.Session);
            Assert.False(runtime.IsRunning);
        }

        private sealed class NullLogger : IFoxgloveLogger
        {
            public void LogWarning(string message) { }
            public void LogError(string message) { }
        }

        [DllImport("libc", EntryPoint = "mkfifo", SetLastError = true)]
        private static extern int MkFifo(string path, uint mode);

        private sealed class LinuxFifoFactAttribute : FactAttribute
        {
            public LinuxFifoFactAttribute()
            {
                if (!RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                    Skip = "Requires Linux FIFO semantics to block an asset open.";
            }
        }

        private sealed class RecordingTransport : IFoxgloveTransport
        {
            public readonly List<(uint ClientId, string Message)> TextMessages = new();
            public bool IsRunning { get; private set; }
            public event Action<uint> OnClientConnected { add { } remove { } }
            public event Action<uint> OnClientDisconnected { add { } remove { } }
            public event Action<uint, string> OnTextReceived { add { } remove { } }
            public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
            public void Start(string host, int port) => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void SendText(uint clientId, string message) => TextMessages.Add((clientId, message));
            public void SendBinary(uint clientId, byte[] data) { }
            public void BroadcastText(string message) { }
            public void BroadcastBinary(byte[] data) { }
            public void Dispose() => IsRunning = false;
        }

        private sealed class FailingStartTransport : IFoxgloveTransport
        {
            public bool IsRunning => false;
            public event Action<uint> OnClientConnected { add { } remove { } }
            public event Action<uint> OnClientDisconnected { add { } remove { } }
            public event Action<uint, string> OnTextReceived { add { } remove { } }
            public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
            public void Start(string host, int port) => throw new InvalidOperationException("transport-start-failed");
            public void Stop() { }
            public void SendText(uint clientId, string message) { }
            public void SendBinary(uint clientId, byte[] data) { }
            public void BroadcastText(string message) { }
            public void BroadcastBinary(byte[] data) { }
            public void Dispose() { }
        }
    }
}
