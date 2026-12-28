// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Assets/Tests/PlayMode
// Purpose: Verifies FoxgloveManager publish cadence diagnostics boundaries and independent fixed-rate publisher scheduling.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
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
    /// <summary>Covers publish cadence diagnostics isolation and independent fixed-time publisher scheduling.</summary>
    [Category("ManagerPublishCadence")]
    public sealed class ManagerPublishCadenceTests
    {
        private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private const BindingFlags AnyStaticOrInstance = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        private GameObject _managerObject;
        private GameObject _publisherObject;
        private FoxgloveManager _manager;
        private FoxgloveRuntime _runtime;

        [TearDown]
        public void Cleanup()
        {
            Time.timeScale = 1f;
            _runtime?.Dispose();
            _runtime = null;
            if (_publisherObject != null)
            {
                Object.DestroyImmediate(_publisherObject);
                _publisherObject = null;
            }
            if (_managerObject != null)
            {
                _managerObject.SetActive(false);
                Object.DestroyImmediate(_managerObject);
                _managerObject = null;
            }
        }

        [Test]
        public void JsonAndProtobufRecordCadenceWhileOrdinaryProviderAndCoreApiStayIsolated()
        {
            Assert.That(typeof(FoxgloveManager).GetMethod("PublishRos2", AnyStaticOrInstance), Is.Null);
            Assert.That(typeof(FoxgloveManager).GetMethod("PublishRos2BridgeCdr", AnyStaticOrInstance), Is.Null);

            _managerObject = new GameObject(nameof(ManagerPublishCadenceTests));
            _managerObject.SetActive(false);
            _manager = _managerObject.AddComponent<FoxgloveManager>();
            typeof(FoxgloveManager).GetField("_startOnEnable", NonPublicInstance).SetValue(_manager, false);

            var provider = new NoOpOrdinaryProvider();
            Assert.That(_manager.RegisterTerunTransportProvider(provider), Is.EqualTo(TerunTransportRegistrationResult.Added));
            _manager.ConfigureTerunTransports(new[] { provider.Id.Value }, subscriptionsEnabled: false, subscribeTransportId: null);
            _managerObject.SetActive(true);
            Assert.That((bool)typeof(FoxgloveManager).GetMethod("BeginTerunTransportSessionIfNeeded", NonPublicInstance).Invoke(_manager, null), Is.True);

            var schemas = new DefaultSchemaRegistry();
            schemas.Register(new SchemaEntry
            {
                Name = "test.CadenceProto",
                Encoding = "protobuf",
                RawContent = new byte[] { 1 }
            });
            var runtimeField = typeof(FoxgloveManager).GetField("_runtime", NonPublicInstance);
            (runtimeField.GetValue(_manager) as FoxgloveRuntime)?.Dispose();
            _runtime = new FoxgloveRuntime(new CadenceRecordingTransport(), new SystemClock(), schemas);
            var mirror = new CadenceRecordingMirrorSink();
            _runtime.SetMirrorSink(mirror);
            _runtime.Start("cadence-test");
            runtimeField.SetValue(_manager, _runtime);
            _manager.PublishCadenceDiagnosticsEnabled = true;

            _manager.PublishJson("/cadence/json", null, new { value = 1 }, 1UL);
            _manager.PublishProto("/cadence/proto", "test.CadenceProto", new byte[] { 1, 2, 3 }, 2UL);

            Assert.That(mirror.Published.Count, Is.EqualTo(2));
            Assert.That(mirror.Published[0].Topic, Is.EqualTo("/cadence/json"));
            Assert.That(mirror.Published[0].Encoding, Is.EqualTo("json"));
            Assert.That(mirror.Published[0].LogTimeNs, Is.EqualTo(1UL));
            Assert.That(Encoding.UTF8.GetString(mirror.Published[0].Payload), Does.Contain("\"value\":1"));
            Assert.That(mirror.Published[1].Topic, Is.EqualTo("/cadence/proto"));
            Assert.That(mirror.Published[1].Encoding, Is.EqualTo("protobuf"));
            Assert.That(mirror.Published[1].LogTimeNs, Is.EqualTo(2UL));
            Assert.That(mirror.Published[1].Payload, Is.EqualTo(new byte[] { 1, 2, 3 }));

            var request = new TerunOrdinaryPayloadRequest(
                "cadence-ordinary",
                "/cadence/ordinary",
                typeof(int).FullName,
                42,
                3UL,
                1UL,
                TerunDeliveryPolicy.ProviderDefault);
            var ordinaryResult = _manager.PublishOrdinaryTransport(provider.Id.Value, in request);
            Assert.That(ordinaryResult.State, Is.EqualTo(TerunTransportRouteResultState.Accepted));

            var summary = BuildAndResetCadenceSummary(_manager);
            Assert.That(summary, Does.Contain("topic=/cadence/json encoding=json messages=1"));
            Assert.That(summary, Does.Contain("topic=/cadence/proto encoding=protobuf messages=1"));
            Assert.That(summary, Does.Not.Contain("/cadence/ordinary"));
        }

        [UnityTest]
        public IEnumerator FixedAndRenderSchedulersTrackIndependentStateAndResetOnEnable()
        {
            _publisherObject = new GameObject("CadenceProbePublisher");
            _publisherObject.SetActive(false);
            var publisher = _publisherObject.AddComponent<ProbePublisher>();
            publisher.ConfigureRate(5f);
            _publisherObject.SetActive(true);
            yield return new WaitForFixedUpdate();

            Assert.That(publisher.CallShouldPublishNow(), Is.True);
            Assert.That(publisher.CallShouldPublishNow(), Is.False);
            Assert.That(publisher.CallShouldPublishNowFixed(), Is.True,
                "Render scheduler consumption must not affect fixed-time scheduler state.");
            Assert.That(publisher.CallShouldPublishNowFixed(), Is.False);

            Time.timeScale = 0f;
            yield return new WaitForSecondsRealtime(0.25f);
            Assert.That(publisher.CallShouldPublishNow(), Is.True,
                "Render scheduler must advance on unscaled time when Time.timeScale is 0.");
            Assert.That(publisher.CallShouldPublishNowFixed(), Is.False,
                "Fixed scheduler must follow Time.fixedTimeAsDouble and stay paused when Time.timeScale is 0.");

            publisher.enabled = false;
            publisher.enabled = true;
            Assert.That(publisher.CallShouldPublishNowFixed(), Is.True,
                "Re-enabling must reset fixed-time scheduler state independently.");
        }

        private static string BuildAndResetCadenceSummary(FoxgloveManager manager)
        {
            var stats = typeof(FoxgloveManager).GetField("_statisticsState", NonPublicInstance).GetValue(manager);
            var diagnostics = stats.GetType().GetField("PublishCadenceDiagnostics", NonPublicInstance).GetValue(stats);
            return (string)diagnostics.GetType().GetMethod("BuildAndResetSummary").Invoke(diagnostics, null);
        }

        private sealed class ProbePublisher : FoxglovePublisherBase
        {
            protected override string SchemaName => "test.CadenceProbe";

            public void ConfigureRate(float rateHz)
            {
                _publishRateSource = PublisherRateSource.OverrideLocal;
                _publishRateHz = rateHz;
                _publishOnEnable = true;
            }

            public bool CallShouldPublishNow() => ShouldPublishNow();
            public bool CallShouldPublishNowFixed() => ShouldPublishNowFixed();
        }

        private sealed class CadenceRecordingMirrorSink : IFoxgloveMirrorSink
        {
            public readonly List<(string Topic, string Encoding, ulong LogTimeNs, byte[] Payload)> Published =
                new List<(string, string, ulong, byte[])>();

            public bool HasChannelDemand(AdvertiseChannel channel) => true;
            public void RegisterChannel(AdvertiseChannel channel) { }
            public void UnregisterChannel(uint channelId) { }

            public void Publish(AdvertiseChannel channel, ulong logTimeNs, byte[] payload)
                => Published.Add((channel.Topic, channel.Encoding, logTimeNs, payload));
        }

        private sealed class CadenceRecordingTransport : IFoxgloveTransport
        {
            public bool IsRunning { get; private set; }
            public void Start(string host, int port) => IsRunning = true;
            public void Stop() => IsRunning = false;
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
            public void SendText(uint clientId, string json) { }
            public void SendBinary(uint clientId, byte[] data) { }
            public void Dispose() => IsRunning = false;

            public event Action<uint> OnClientConnected { add { } remove { } }
            public event Action<uint> OnClientDisconnected { add { } remove { } }
            public event Action<uint, string> OnTextReceived { add { } remove { } }
            public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
        }

        private sealed class NoOpOrdinaryProvider : ITerunTransportProvider
        {
            public TerunTransportId Id { get; } = new TerunTransportId("tests.cadence.ordinary");
            public TerunTransportCapabilities Capabilities => TerunTransportCapabilities.Publish;
            public TerunTransportLifecycleState LifecycleState => TerunTransportLifecycleState.Available;

            public bool TryCaptureSession(ulong generation, out ITerunTransportSession session, out string reason)
            {
                session = new NoOpOrdinarySession(Id, generation);
                reason = string.Empty;
                return true;
            }
        }

        private sealed class NoOpOrdinarySession : ITerunTransportSession, ITerunOrdinaryPayloadMapper
        {
            public NoOpOrdinarySession(TerunTransportId id, ulong generation)
            {
                Id = id;
                Generation = generation;
            }

            public TerunTransportId Id { get; }
            public TerunTransportCapabilities Capabilities => TerunTransportCapabilities.Publish;
            public ulong Generation { get; }
            string ITerunOrdinaryPayloadMapper.StableMapperId => Id.Value;

            bool ITerunOrdinaryPayloadMapper.TryMap(
                in TerunOrdinaryPayloadRequest request,
                out TerunOrdinaryPayloadContribution contribution,
                out string reason)
            {
                contribution = new TerunOrdinaryPayloadContribution("test.Ordinary", new byte[] { 1 }, "json", "jsonschema");
                reason = string.Empty;
                return true;
            }

            public TerunTransportPublishResult Publish(in TerunTransportPublishRoute route)
                => TerunTransportPublishResult.Accepted();

            public TerunTransportSubscribeResult Subscribe(in TerunTransportSubscribeRoute route)
                => TerunTransportSubscribeResult.Unavailable("not used");

            public void Dispose() { }
        }
    }
}
