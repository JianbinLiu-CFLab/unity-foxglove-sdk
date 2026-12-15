// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Assets/Tests/EditMode/Plan229Contracts
// Purpose: Unity EditMode behavioral contract tests for FoxgloveManager replay cursor endpoint lifecycle,
// one-shot cursor/remote-MCAP diagnostics, and replay message/batch event forwarding.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.EditMode.Plan229Contracts
{
    public sealed class ManagerReplayCursorEditModeTests
    {
        private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        private GameObject _host;
        private FoxgloveManager _manager;
        private string _tempDir;
        private readonly List<(LogType Type, string Message)> _logs = new List<(LogType, string)>();

        [SetUp]
        public void SetUp()
        {
            _logs.Clear();
            Application.logMessageReceived += CaptureLog;
            _tempDir = Path.Combine(Path.GetTempPath(), "plan229b_replay_cursor_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);

            _host = new GameObject(nameof(ManagerReplayCursorEditModeTests));
            _host.SetActive(false);
            _manager = _host.AddComponent<FoxgloveManager>();
            SetField(_manager, "_startOnEnable", false);
            SetField(_manager, "_host", "127.0.0.1");
            SetField(_manager, "_port", GetFreeLoopbackPort());
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= CaptureLog;
            try
            {
                if (_manager != null)
                {
                    if (_manager.IsRunning)
                        _manager.StopServer();
                    InvokeNonPublic(_manager, "EndFoxRunTransportSession");
                    _manager.Runtime?.Dispose();
                }
            }
            finally
            {
                if (_host != null)
                    Object.DestroyImmediate(_host);
                if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
                    Directory.Delete(_tempDir, recursive: true);
            }
        }

        [Test]
        public void ReplayCursorStartupFailureDisablesExternalCursorWithoutAbortingServer()
        {
            SetField(_manager, "_enableReplayCursorBridge", true);
            SetField(_manager, "_replayCursorBridgePort", GetFreeLoopbackPort());
            SetProperty(
                _manager,
                "ReplayCursorEndpointStartForTests",
                new Action<
                    UnityReplayCursorEndpoint,
                    UnityReplayCursorEndpointOptions,
                    Func<ReplayCursorRequest, UnityReplayCursorEndpointQueueResult>,
                    Func<ReplayCursorState>>(
                    (_, _, _, _) => throw new InvalidOperationException("injected-cursor-bind-failure")));

            _manager.StartServer();

            Assert.That(_manager.IsRunning, Is.True);
            Assert.That(_manager.Runtime.GetExternalReplayCursorState().Available, Is.False);
            Assert.That(
                _manager.Runtime.TryEnqueueExternalReplayCursor(
                    ReplayCursorRequest.CreateForTests(1_000_000_000UL, "ext-disabled", 1),
                    out _),
                Is.EqualTo(ExternalReplayCursorEnqueueResult.Disabled));
            Assert.That(
                _logs.Any(e => e.Type == LogType.Warning
                    && e.Message.Contains("[Foxglove] Replay cursor bridge disabled: injected-cursor-bind-failure")),
                Is.True);

            SetField(_manager, "_enableReplayCursorBridge", false);
            Assert.That((bool)InvokeNonPublic(_manager, "ShouldRunReplayCursorEndpoint"), Is.False);

            _manager.StopServer();
            Assert.That(GetField<bool>(_manager, "_replayCursorEndpointConfigKnown"), Is.False);
        }

        [Test]
        public void ExternalReplayCursorLogsUnavailableAndFirstAcceptedCursorOnceWithDiagnostics()
        {
            Func<ReplayCursorRequest, UnityReplayCursorEndpointQueueResult> capturedQueue = null;
            Func<ReplayCursorState> capturedGetState = null;

            SetField(_manager, "_enableReplayCursorBridge", true);
            SetField(_manager, "_enableReplay", false);
            SetProperty(
                _manager,
                "ReplayCursorEndpointStartForTests",
                new Action<
                    UnityReplayCursorEndpoint,
                    UnityReplayCursorEndpointOptions,
                    Func<ReplayCursorRequest, UnityReplayCursorEndpointQueueResult>,
                    Func<ReplayCursorState>>(
                    (_, _, queue, getState) =>
                    {
                        capturedQueue = queue;
                        capturedGetState = getState;
                    }));

            // Part A: replay disabled -> ReplayUnavailable logs one-shot warning and reports unavailable state.
            _manager.StartServer();
            Assert.That(capturedQueue, Is.Not.Null);
            Assert.That(capturedGetState, Is.Not.Null);

            var req1 = ReplayCursorRequest.CreateForTests(1_000_000_000UL, "ext-unavail", 1);
            var req2 = ReplayCursorRequest.CreateForTests(1_100_000_000UL, "ext-unavail", 2);
            var res1 = capturedQueue(req1);
            var res2 = capturedQueue(req2);
            Assert.That(res1.Success, Is.False);
            Assert.That(res2.Success, Is.False);

            var unavailableWarnings = _logs.Count(e =>
                e.Type == LogType.Warning
                && e.Message.Contains("Foxglove timeline sync is on but external cursor control is unavailable"));
            Assert.That(unavailableWarnings, Is.EqualTo(1));
            Assert.That(capturedGetState().Available, Is.False);

            _manager.StopServer();
            _logs.Clear();

            // Part B: replay enabled -> first accepted cursor logs source attribution once and reports available state.
            var mcapPath = WriteTestMcapFile(Path.Combine(_tempDir, "cursor_sync.mcap"));
            SetField(_manager, "_port", GetFreeLoopbackPort());
            SetField(_manager, "_enableReplay", true);
            SetField(_manager, "_replayFilePath", mcapPath);
            SetField(_manager, "_replayAutoPlay", false);

            _manager.StartServer();
            Assert.That(_manager.Runtime.ReplayEnabled, Is.True);

            var ok1 = capturedQueue(ReplayCursorRequest.CreateForTests(1_000_000_000UL, "foxglove-ext", 10));
            var ok2 = capturedQueue(ReplayCursorRequest.CreateForTests(1_050_000_000UL, "foxglove-ext", 11));
            Assert.That(ok1.Success, Is.True);
            Assert.That(ok2.Success, Is.True);

            var firstCursorLogs = _logs.Count(e =>
                e.Type == LogType.Log
                && e.Message.Contains("[Foxglove] Replay cursor bridge received cursor from foxglove-ext"));
            Assert.That(firstCursorLogs, Is.EqualTo(1));
            Assert.That(capturedGetState().Available, Is.True);
            Assert.That(capturedGetState().ReplayEnabled, Is.True);
        }

        [Test]
        public void RemoteMcapWithoutTokenEmitsOneShotWildcardCorsWarningAndEnablesCursorEndpoint()
        {
            var mcapPath = WriteTestMcapFile(Path.Combine(_tempDir, "remote_mcap.mcap"));
            var remotePort = GetFreeLoopbackPort();
            var cursorStartCount = 0;

            SetField(_manager, "_enableReplay", true);
            SetField(_manager, "_replayFilePath", mcapPath);
            SetField(_manager, "_enableReplayCursorBridge", false);
            SetField(_manager, "_enableRemoteMcapFileServer", true);
            SetField(_manager, "_remoteMcapFileServerHost", "127.0.0.1");
            SetField(_manager, "_remoteMcapFileServerPort", remotePort);
            SetField(_manager, "_remoteMcapFileServerToken", string.Empty);

            SetProperty(
                _manager,
                "ReplayCursorEndpointStartForTests",
                new Action<
                    UnityReplayCursorEndpoint,
                    UnityReplayCursorEndpointOptions,
                    Func<ReplayCursorRequest, UnityReplayCursorEndpointQueueResult>,
                    Func<ReplayCursorState>>(
                    (_, _, _, _) => cursorStartCount++));

            _manager.StartServer();

            Assert.That(_manager.IsRunning, Is.True);
            Assert.That((bool)InvokeNonPublic(_manager, "ShouldRunReplayCursorEndpoint"), Is.True);
            Assert.That(cursorStartCount, Is.EqualTo(1));

            var tokenlessWarnings = _logs.Count(e =>
                e.Type == LogType.Warning
                && e.Message.Contains("Remote MCAP file URL is running without a bearer token"));
            Assert.That(tokenlessWarnings, Is.EqualTo(1));

            // Calling warning check again while still tokenless stays deduplicated.
            var opts = new RemoteMcapHttpOptions
            {
                Host = "127.0.0.1",
                Port = remotePort,
                McapPath = mcapPath,
                RequiredBearerToken = string.Empty
            };
            InvokeNonPublic(_manager, "WarnIfRemoteMcapFileServerHasNoToken", opts);
            var afterRepeat = _logs.Count(e =>
                e.Type == LogType.Warning
                && e.Message.Contains("Remote MCAP file URL is running without a bearer token"));
            Assert.That(afterRepeat, Is.EqualTo(1));
        }

        [Test]
        public void ManagerForwardsReplayMessageContextAndBatchCompletedFromReplayController()
        {
            var mcapPath = WriteTestMcapFile(Path.Combine(_tempDir, "forwarders.mcap"));
            SetField(_manager, "_enableReplay", true);
            SetField(_manager, "_replayFilePath", mcapPath);
            SetField(_manager, "_replayAutoPlay", false);

            var receivedContexts = new List<ReplayMessageContext>();
            var receivedBatches = new List<ReplayBatchContext>();
            var receivedRawTopics = new List<string>();
            _manager.OnReplayMessage += (topic, _) => receivedRawTopics.Add(topic);
            _manager.OnReplayMessageContext += ctx => receivedContexts.Add(ctx);
            _manager.OnReplayBatchCompleted += batch => receivedBatches.Add(batch);

            _manager.StartServer();
            Assert.That(_manager.Runtime.ReplayEnabled, Is.True);

            _manager.Runtime.ReplaySeek(1_050_000_000UL);
            _manager.Runtime.Tick();

            Assert.That(receivedRawTopics, Does.Contain("/plan229b/replay_fwd"));
            Assert.That(receivedContexts.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(receivedContexts.Any(c =>
                c.Topic == "/plan229b/replay_fwd"
                && c.SchemaName == "plan229b.TestMsg"),
                Is.True);
            Assert.That(receivedBatches.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(receivedBatches.Any(b => b.MessageCount >= 1), Is.True);
        }

        private static string WriteTestMcapFile(string path)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new McapWriter(fs))
            {
                var schemaBytes = Encoding.UTF8.GetBytes("{}");
                writer.WriteMagic();
                writer.WriteHeader("foxglove", "unity2foxglove");
                writer.WriteSchema(1, "plan229b.TestMsg", "jsonschema", schemaBytes);
                writer.WriteChannel(1, 1, "/plan229b/replay_fwd", "json", new Dictionary<string, string>());
                writer.WriteMessage(1, 1u, 1_000_000_000UL, 1_000_000_000UL, Encoding.UTF8.GetBytes("{\"v\":1}"));
                writer.WriteMessage(1, 2u, 1_050_000_000UL, 1_050_000_000UL, Encoding.UTF8.GetBytes("{\"v\":2}"));
                writer.WriteDataEnd();
                var summaryStart = (ulong)fs.Position;
                writer.WriteSchema(1, "plan229b.TestMsg", "jsonschema", schemaBytes);
                writer.WriteChannel(1, 1, "/plan229b/replay_fwd", "json", new Dictionary<string, string>());
                writer.WriteStatistics(
                    messageCount: 2UL,
                    schemaCount: 1,
                    channelCount: 1u,
                    attachmentCount: 0u,
                    metadataCount: 0u,
                    chunkCount: 0u,
                    startTime: 1_000_000_000UL,
                    endTime: 1_050_000_000UL,
                    channelMessageCounts: new Dictionary<ushort, ulong> { { 1, 2UL } });
                writer.WriteFooter(summaryStart, 0UL, 0u);
                writer.WriteMagic();
            }

            return path;
        }

        private void CaptureLog(string condition, string stackTrace, LogType type)
        {
            _logs.Add((type, condition ?? string.Empty));
        }

        private static int GetFreeLoopbackPort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            finally
            {
                listener.Stop();
            }
        }

        private static void SetField(object target, string name, object value)
        {
            var field = FindField(target.GetType(), name);
            Assert.That(field, Is.Not.Null, "Missing field: " + name);
            field.SetValue(target, value);
        }

        private static T GetField<T>(object target, string name)
        {
            var field = FindField(target.GetType(), name);
            Assert.That(field, Is.Not.Null, "Missing field: " + name);
            return (T)field.GetValue(target);
        }

        private static void SetProperty(object target, string name, object value)
        {
            var prop = target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(prop, Is.Not.Null, "Missing property: " + name);
            prop.SetValue(target, value);
        }

        private static FieldInfo FindField(Type type, string name)
        {
            while (type != null)
            {
                var field = type.GetField(name, NonPublicInstance);
                if (field != null)
                    return field;
                type = type.BaseType;
            }

            return null;
        }

        private static object InvokeNonPublic(object target, string methodName, params object[] args)
        {
            var method = target.GetType().GetMethod(methodName, NonPublicInstance);
            Assert.That(method, Is.Not.Null, "Missing method: " + methodName);
            return method.Invoke(target, args);
        }
    }
}
