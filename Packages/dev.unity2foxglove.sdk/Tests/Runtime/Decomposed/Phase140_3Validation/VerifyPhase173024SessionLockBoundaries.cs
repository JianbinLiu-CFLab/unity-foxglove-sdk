// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Validates Phase 140-3 recording/replay controller review fixes.

using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Transport;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Review-driven validation for recording/replay controller defects found in Phase 140-3.
    /// </summary>
    public static partial class Phase140_3Validation
    {
        private static void VerifyPhase173_024SessionLockBoundaries()
        {
            var publishing = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Core/Session/Decomposed/FoxgloveSession/FoxgloveSession.Publishing.cs");
            var copy = PhaseValidationSourceHelpers.TrySourceMethod(publishing, "private List<(uint clientId, uint subscriptionId)> CopySubscribersForPublish") ?? string.Empty;

            // Positive session scratch/lock/disposal/broadcast contracts migrated to SessionReplayAndTransportSecurityContractsTests.
            Check(!copy.Contains("SendBinary", StringComparison.Ordinal)
                  && !copy.Contains("SendDataBinary", StringComparison.Ordinal),
                "173-024A: FoxgloveSession CopySubscribersForPublish never performs transport sends under the subscriber scratch lock");
        }

        private static ReplayMessageContext NewTestContext(string topic, string message = "phase140_3")
        {
            return new ReplayMessageContext(
                channelId: 10,
                topic: topic,
                messageEncoding: "json",
                schemaName: "phase140_3.Message",
                schemaEncoding: "json",
                logTimeNs: 100,
                replayStartTimeNs: 0,
                payload: System.Text.Encoding.UTF8.GetBytes(message),
                replaySessionId: 1);
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new InvalidOperationException("Could not find repository root.");

            var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        }

        private static T GetPrivateField<T>(object target, string name)
        {
            var field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null)
                throw new MissingFieldException(target.GetType().FullName, name);
            return (T)field.GetValue(target);
        }

        private static string NewTempRoot()
        {
            var path = Path.Combine(Path.GetTempPath(), "u2f-phase140-3-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static void TryDeleteDirectory(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
                return;

            try { Directory.Delete(path, recursive: true); }
            catch { }
        }

        private static void Check(bool condition, string name)
        {
            if (!condition)
                throw new Exception(name);

            _passed++;
            Console.WriteLine("[PASS] " + name);
        }

        private sealed class Phase140_3FakeTransport : IFoxgloveTransport
        {
            public bool IsRunning { get; private set; }
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;

            public void Start(string host, int port) => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void Dispose() => Stop();
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
            public void SendText(uint clientId, string json) { }
            public void SendBinary(uint clientId, byte[] data) { }
            public void Connect(uint clientId) => OnClientConnected?.Invoke(clientId);
            public void Disconnect(uint clientId) => OnClientDisconnected?.Invoke(clientId);
            public void Text(uint clientId, string json) => OnTextReceived?.Invoke(clientId, json);
            public void Binary(uint clientId, byte[] data) => OnBinaryReceived?.Invoke(clientId, data);
        }
    }
}
