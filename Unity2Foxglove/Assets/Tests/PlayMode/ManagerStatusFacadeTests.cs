// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Assets/Tests/PlayMode
// Purpose: Verifies FoxgloveManager status facade delegation, not-running warning debounce, and logger isolation.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.PlayMode
{
    /// <summary>Covers FoxgloveManager explicit status publishing/removal and UnityLogger isolation.</summary>
    [Category("ManagerStatusFacade")]
    public sealed class ManagerStatusFacadeTests
    {
        private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        private GameObject _managerObject;
        private FoxgloveManager _manager;
        private FoxgloveRuntime _runtime;

        [SetUp]
        public void CreateStoppedManager()
        {
            _managerObject = new GameObject(nameof(ManagerStatusFacadeTests));
            _managerObject.SetActive(false);
            _manager = _managerObject.AddComponent<FoxgloveManager>();
            typeof(FoxgloveManager).GetField("_startOnEnable", NonPublicInstance).SetValue(_manager, false);
            _managerObject.SetActive(true);
        }

        [TearDown]
        public void DestroyManager()
        {
            _runtime?.Dispose();
            _runtime = null;
            if (_managerObject != null)
            {
                Object.DestroyImmediate(_managerObject);
                _managerObject = null;
            }
        }

        [Test]
        public void StatusHelpersWarnOnceWhenServerIsNotRunning()
        {
            Assert.That(_manager.IsRunning, Is.False);
            LogAssert.Expect(LogType.Warning, new Regex("PublishStatus called but server is not running"));

            _manager.PublishStatus(FoxgloveStatusLevel.Info, "ignored info", "id/1");
            _manager.PublishWarningStatus("ignored warning", "id/2");
            _manager.RemoveStatus("id/1");

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void RemoveStatusWarnsOnceWhenServerIsNotRunning()
        {
            Assert.That(_manager.IsRunning, Is.False);
            LogAssert.Expect(LogType.Warning, new Regex("RemoveStatus called but server is not running"));

            _manager.RemoveStatus("id/1");
            _manager.PublishErrorStatus("ignored error", "id/2");

            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void StatusHelpersDelegateToRuntimeAndUnityLoggerDoesNotEmitStatus()
        {
            var runtimeField = typeof(FoxgloveManager).GetField("_runtime", NonPublicInstance);
            (runtimeField.GetValue(_manager) as FoxgloveRuntime)?.Dispose();
            var transport = new StatusRecordingTransport();
            _runtime = new FoxgloveRuntime(transport, new SystemClock(), new DefaultSchemaRegistry());
            _runtime.Start("status-facade-test");
            runtimeField.SetValue(_manager, _runtime);
            Assert.That(_manager.IsRunning, Is.True);

            _manager.PublishStatus(FoxgloveStatusLevel.Info, "generic", "s/generic");
            _manager.PublishInfoStatus("info msg", "s/info");
            _manager.PublishWarningStatus("warn msg", "s/warn");
            _manager.PublishErrorStatus("error msg", "s/err");
            _manager.RemoveStatus("s/info", "s/err");

            Assert.That(transport.BroadcastTexts, Has.Count.EqualTo(5));
            Assert.That(transport.BroadcastTexts[0], Does.Contain("\"op\":\"status\"").And.Contain("\"level\":0").And.Contain("\"message\":\"generic\"").And.Contain("\"id\":\"s/generic\""));
            Assert.That(transport.BroadcastTexts[1], Does.Contain("\"op\":\"status\"").And.Contain("\"level\":0").And.Contain("\"message\":\"info msg\"").And.Contain("\"id\":\"s/info\""));
            Assert.That(transport.BroadcastTexts[2], Does.Contain("\"op\":\"status\"").And.Contain("\"level\":1").And.Contain("\"message\":\"warn msg\"").And.Contain("\"id\":\"s/warn\""));
            Assert.That(transport.BroadcastTexts[3], Does.Contain("\"op\":\"status\"").And.Contain("\"level\":2").And.Contain("\"message\":\"error msg\"").And.Contain("\"id\":\"s/err\""));
            Assert.That(transport.BroadcastTexts[4], Does.Contain("\"op\":\"removeStatus\"").And.Contain("\"statusIds\":[\"s/info\",\"s/err\"]"));

            transport.BroadcastTexts.Clear();
            var logger = new UnityLogger();
            LogAssert.Expect(LogType.Warning, "[Foxglove] sample warning");
            LogAssert.Expect(LogType.Error, "[Foxglove] sample error");
            logger.LogWarning("sample warning");
            logger.LogError("sample error");

            Assert.That(transport.BroadcastTexts, Is.Empty, "UnityLogger must not forward logs to Foxglove status messages.");
        }

        private sealed class StatusRecordingTransport : IFoxgloveTransport
        {
            public bool IsRunning { get; private set; }
            public List<string> BroadcastTexts { get; } = new List<string>();

            public void Start(string host, int port) => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void BroadcastText(string json) => BroadcastTexts.Add(json);
            public void BroadcastBinary(byte[] data) { }
            public void SendText(uint clientId, string json) { }
            public void SendBinary(uint clientId, byte[] data) { }
            public void Dispose() => IsRunning = false;

            public event Action<uint> OnClientConnected { add { } remove { } }
            public event Action<uint> OnClientDisconnected { add { } remove { } }
            public event Action<uint, string> OnTextReceived { add { } remove { } }
            public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
        }
    }
}
