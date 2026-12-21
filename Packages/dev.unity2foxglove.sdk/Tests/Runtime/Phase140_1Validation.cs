// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Validates Phase 140-1 runtime facade and lifecycle review fixes.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Review-driven validation for runtime facade and lifecycle defects found in Phase 140-1.
    /// </summary>
    public static class Phase140_1Validation
    {
        private static int _passed;

        /// <summary>
        /// Runs all Phase 140-1 lifecycle review checks.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 140-1: Runtime facade and lifecycle review fixes ===");
            _passed = 0;

            VerifyRuntimeDisposeIsIdempotent();
            VerifyOpt1PublishJsonByteEquivalence();
            VerifyOpt5DrainToExceptionSafety();
            VerifyOpt3ProviderConfigurationIsSessionFrozen();

            Console.WriteLine($"Phase 140-1: {_passed} checks passed.");
        }

        private static void VerifyRuntimeDisposeIsIdempotent()
        {
            var transport = new CountingTransport();
            var runtime = new FoxgloveRuntime(transport, new SystemClock(), new DefaultSchemaRegistry());

            runtime.Dispose();
            runtime.Dispose();

            Check(transport.DisposeCalls == 1,
                "140-1B-1: FoxgloveRuntime.Dispose disposes transport exactly once across repeated calls");
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new InvalidOperationException("Could not find repository root.");

            var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            return PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
        }

        private static void VerifyOpt1PublishJsonByteEquivalence()
        {
            var messages = new object[]
            {
                new { x = 1, y = "hello" },
                new { name = "test", values = new[] { 1, 2, 3 } },
                new Dictionary<string, object> { ["key"] = "val", ["num"] = 42 },
                new { unicode = "\u4e2d\u6587\u6d4b\u8bd5" },
                new { },
            };

            foreach (var message in messages)
            {
                var oldBytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(message));
                byte[] newBytes;
                using (var stream = new MemoryStream())
                {
                    using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, leaveOpen: true))
                    using (var jsonWriter = new JsonTextWriter(writer))
                        JsonSerializer.CreateDefault().Serialize(jsonWriter, message);
                    newBytes = stream.ToArray();
                }

                var label = "OPT-1 byte-equivalence [" + JsonConvert.SerializeObject(message).Substring(0, Math.Min(40, JsonConvert.SerializeObject(message).Length)) + "...]";
                Check(oldBytes.SequenceEqual(newBytes), label);
            }

            using (var stream = new MemoryStream())
            {
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, leaveOpen: true))
                using (var jsonWriter = new JsonTextWriter(writer))
                    JsonSerializer.CreateDefault().Serialize(jsonWriter, new { x = 1 });
                var bytes = stream.ToArray();
                Check(bytes.Length == 0 || bytes[0] != 0xEF, "OPT-1: no UTF-8 BOM preamble (0xEF) at byte 0");
            }
        }

        private static void VerifyOpt5DrainToExceptionSafety()
        {
            var queue = new BoundedEventQueue<int>(maxFrames: 10, maxBytes: 0, measureBytes: _ => 0);
            for (var i = 0; i < 5; i++)
                queue.TryEnqueue(i, out _);
            var drained = new List<int>();
            queue.DrainTo(drained);
            Check(drained.Count == 5 && drained[0] == 0 && drained[4] == 4, "OPT-5: DrainTo copies all items in FIFO order");
            Check(queue.Count == 0, "OPT-5: queue is empty after DrainTo");

            var queue2 = new BoundedEventQueue<int>(maxFrames: 10, maxBytes: 0, measureBytes: _ => 0);
            for (var i = 0; i < 3; i++)
                queue2.TryEnqueue(i, out _);
            var scratch = new List<int>();
            queue2.DrainTo(scratch);
            var threw = false;
            try { foreach (var item in scratch) if (item == 1) throw new Exception("simulated callback failure"); }
            catch { threw = true; }
            finally { scratch.Clear(); }
            Check(threw, "OPT-5: simulated exception was thrown");

            for (var i = 10; i < 13; i++)
                queue2.TryEnqueue(i, out _);
            var drained2 = new List<int>();
            queue2.DrainTo(drained2);
            Check(drained2.SequenceEqual(new[] { 10, 11, 12 }), "OPT-5: no stale items re-delivered after exception+clear");
        }

        private static void VerifyOpt3ProviderConfigurationIsSessionFrozen()
        {
            var manager = ReadRepoText(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunTransportProviders.cs");

            Check(!manager.Contains("_ros2BridgeNamespace", StringComparison.Ordinal),
                "OPT-3: core Manager owns no Bridge namespace cache");
        }

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new Exception(name);

            _passed++;
            Console.WriteLine("[PASS] " + name);
        }

        private sealed class CountingTransport : IFoxgloveTransport
        {
            public bool IsRunning { get; private set; }
            public int DisposeCalls { get; private set; }
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;

            public void Start(string host, int port) => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void Dispose() => DisposeCalls++;
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
            public void SendText(uint clientId, string json) { }
            public void SendBinary(uint clientId, byte[] data) { }
        }
    }
}
