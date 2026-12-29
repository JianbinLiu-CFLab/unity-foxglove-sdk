using System;
using System.Collections;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using UnityEngine;
using UnityEngine.TestTools;

namespace Unity2Foxglove.Tests.PlayMode
{
    [Category("OrdinaryTransportDemand")]
    public sealed class OrdinaryTransportDemandTests
    {
        private GameObject _managerObject;
        private GameObject _contractObject;

        [UnityTearDown]
        public IEnumerator ReleaseOrdinaryTransportDemandFixture()
        {
            if (_managerObject != null)
            {
                _managerObject.SetActive(false);
                UnityEngine.Object.Destroy(_managerObject);
                _managerObject = null;
            }
            if (_contractObject != null)
            {
                UnityEngine.Object.Destroy(_contractObject);
                _contractObject = null;
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator SceneExplicitMapperDoesNotCreateInheritedOrdinaryDemand()
        {
            var manager = CreateStoppedManager();
            var inherited = new OrdinaryDemandFixtureProvider(hasMapper: false);
            var explicitMapper = new OrdinaryDemandFixtureProvider(
                hasMapper: true, "tests.ordinary-demand.explicit");
            Assert.That(manager.RegisterTerunTransportProvider(inherited),
                Is.EqualTo(TerunTransportRegistrationResult.Added));
            Assert.That(manager.RegisterTerunTransportProvider(explicitMapper),
                Is.EqualTo(TerunTransportRegistrationResult.Added));
            manager.ConfigureTerunTransports(new[] { inherited.Id.Value },
                subscriptionsEnabled: false, subscribeTransportId: null);
            _contractObject = new GameObject(nameof(ExplicitPublishTransportSource));
            _contractObject.AddComponent<ExplicitPublishTransportSource>().TransportId =
                explicitMapper.Id.Value;

            _managerObject.SetActive(true);
            yield return null;

            var session = manager.ActiveTerunTransportSession;
            Assert.That(session, Is.Not.Null);
            Assert.That(session.PublishTransportIds,
                Is.EquivalentTo(new[] { inherited.Id, explicitMapper.Id }));
            Assert.That(explicitMapper.Captured is ITerunOrdinaryPayloadMapper, Is.True);
            var request = new TerunOrdinaryPayloadRequest(
                "tests.ordinary-demand.publisher", "/tests/ordinary-demand", typeof(int).FullName,
                1, 1UL, 0UL, TerunDeliveryPolicy.ProviderDefault);
            Assert.That(manager.PublishOrdinaryTransports(in request).Matched, Is.Zero);
            Assert.That(manager.HasOrdinaryTransportDemand, Is.False,
                "A scene-explicit mapper must not create demand that inherited ordinary fan-out never serves.");
        }

        [UnityTest]
        public IEnumerator ReconfiguringDuringCaptureKeepsTheFrozenInheritedSelection()
        {
            var manager = CreateStoppedManager();
            var next = new TerunTransportId("tests.ordinary-demand.next");
            var provider = new OrdinaryDemandFixtureProvider(hasMapper: true,
                onCapture: () => manager.ConfigureTerunTransports(new[] { next.Value },
                    subscriptionsEnabled: false, subscribeTransportId: null));
            Assert.That(manager.RegisterTerunTransportProvider(provider),
                Is.EqualTo(TerunTransportRegistrationResult.Added));
            manager.ConfigureTerunTransports(new[] { provider.Id.Value },
                subscriptionsEnabled: false, subscribeTransportId: null);

            _managerObject.SetActive(true);
            yield return null;

            var session = manager.ActiveTerunTransportSession;
            Assert.That(session, Is.Not.Null);
            Assert.That(session.PublishTransportIds, Is.EqualTo(new[] { provider.Id }));
            Assert.That(manager.ConfiguredTerunPublishTransportIds, Is.EqualTo(new[] { next }));
            Assert.That(manager.HasOrdinaryTransportDemand, Is.True,
                "Ordinary routing must keep the inherited IDs frozen before Provider capture.");
        }

        [UnityTest]
        public IEnumerator ServerStartWaitsUntilTheConfiguredTransportIsRegistered()
        {
            var manager = CreateStoppedManager();
            var provider = new OrdinaryDemandFixtureProvider(hasMapper: true);
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            typeof(FoxgloveManager).GetField("_port", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(manager, ((IPEndPoint)listener.LocalEndpoint).Port);
            listener.Stop();
            manager.ConfigureTerunTransports(new[] { provider.Id.Value },
                subscriptionsEnabled: true, subscribeTransportId: "foxglove.websocket");
            LogAssert.Expect(LogType.Warning, new Regex(
                "Transport session capture failed closed for '" + Regex.Escape(provider.Id.Value) + "'"));

            _managerObject.SetActive(true);
            manager.StartServer();
            yield return null;

            Assert.That(manager.IsRunning, Is.False);
            Assert.That(manager.ActiveTerunTransportSession, Is.Null);
            Assert.That(manager.LastTerunTransportSessionCaptureError.Value.Code,
                Is.EqualTo(TerunTransportSessionCaptureFailure.Missing));
            Assert.That(manager.LastTerunTransportSessionCaptureError.Value.TransportId, Is.EqualTo(provider.Id));
            Assert.That(manager.ActiveTerunSubscriptionSessionPolicy.SubscriptionsEnabled, Is.False);

            manager.RegisterTerunTransportProvider(provider);
            yield return null;
            yield return null;

            Assert.That(manager.IsRunning, Is.True);
            Assert.That(manager.LastTerunTransportSessionCaptureError, Is.Null);
            Assert.That(manager.ActiveTerunTransportSession.PublishTransportIds, Is.EqualTo(new[] { provider.Id }));
            Assert.That(manager.ActiveTerunSubscriptionSessionPolicy.SubscriptionsEnabled, Is.True);
        }

        private FoxgloveManager CreateStoppedManager()
        {
            _managerObject = new GameObject(nameof(OrdinaryTransportDemandTests));
            _managerObject.SetActive(false);
            var manager = _managerObject.AddComponent<FoxgloveManager>();
            var startOnEnable = typeof(FoxgloveManager).GetField(
                "_startOnEnable", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(startOnEnable, Is.Not.Null);
            startOnEnable.SetValue(manager, false);
            return manager;
        }

        [UnityTest]
        public IEnumerator SelectedMapperHasDemandWhileWebSocketIsStopped()
            => VerifyStoppedWebSocketOrdinaryDemand(hasMapper: true);

        [UnityTest]
        public IEnumerator SelectedNonMapperHasNoOrdinaryDemandWhileWebSocketIsStopped()
            => VerifyStoppedWebSocketOrdinaryDemand(hasMapper: false);

        private IEnumerator VerifyStoppedWebSocketOrdinaryDemand(bool hasMapper)
        {
            var manager = CreateStoppedManager();
            var provider = new OrdinaryDemandFixtureProvider(hasMapper);
            Assert.That(manager.RegisterTerunTransportProvider(provider),
                Is.EqualTo(TerunTransportRegistrationResult.Added));
            manager.ConfigureTerunTransports(new[] { provider.Id.Value },
                subscriptionsEnabled: false, subscribeTransportId: null);
            Assert.That(manager.ActiveTerunTransportSession, Is.Null);
            Assert.That(manager.HasOrdinaryTransportDemand, Is.False);

            _managerObject.SetActive(true);
            yield return null;

            Assert.That(manager.IsRunning, Is.False, "This fixture requires a stopped WebSocket server.");
            Assert.That(manager.LastTerunTransportSessionCaptureError, Is.Null);
            var session = manager.ActiveTerunTransportSession;
            Assert.That(session, Is.Not.Null);
            Assert.That(session.PublishTransportIds, Is.EqualTo(new[] { provider.Id }));
            Assert.That(session.PublishTransports, Has.Count.EqualTo(1));
            var captured = provider.Captured;
            Assert.That(captured, Is.Not.Null);
            Assert.That(session.PublishTransports[0], Is.SameAs(captured));
            Assert.That(captured is ITerunOrdinaryPayloadMapper, Is.EqualTo(hasMapper));
            Assert.That(captured.IsDisposed, Is.False);
            Assert.That(manager.HasOrdinaryTransportDemand, Is.EqualTo(hasMapper),
                "Ordinary transport demand must reflect the captured publish session while WebSocket is stopped.");

            manager.enabled = false;

            Assert.That(manager.ActiveTerunTransportSession, Is.Null);
            Assert.That(manager.HasOrdinaryTransportDemand, Is.False);
            Assert.That(captured.IsDisposed, Is.True);
        }

        private sealed class OrdinaryDemandFixtureProvider : ITerunTransportProvider
        {
            private readonly bool _hasMapper;
            private readonly Action _onCapture;

            public OrdinaryDemandFixtureProvider(
                bool hasMapper, string id = "tests.ordinary-demand", Action onCapture = null)
            {
                _hasMapper = hasMapper;
                _onCapture = onCapture;
                Id = new TerunTransportId(id);
            }

            public TerunTransportId Id { get; }
            public TerunTransportCapabilities Capabilities => TerunTransportCapabilities.Publish;
            public TerunTransportLifecycleState LifecycleState => TerunTransportLifecycleState.Available;
            public OrdinaryDemandFixtureSession Captured { get; private set; }

            bool ITerunTransportProvider.TryCaptureSession(
                ulong generation, out ITerunTransportSession session, out string reason)
            {
                _onCapture?.Invoke();
                Captured = _hasMapper
                    ? new OrdinaryDemandFixtureMapperSession(Id, generation)
                    : new OrdinaryDemandFixtureSession(Id, generation);
                session = Captured;
                reason = string.Empty;
                return true;
            }
        }

        private class OrdinaryDemandFixtureSession : ITerunTransportSession
        {
            public OrdinaryDemandFixtureSession(TerunTransportId id, ulong generation)
            {
                Id = id;
                Generation = generation;
            }

            public TerunTransportId Id { get; }
            public TerunTransportCapabilities Capabilities => TerunTransportCapabilities.Publish;
            public ulong Generation { get; }
            public bool IsDisposed { get; private set; }

            TerunTransportPublishResult ITerunTransportSession.Publish(in TerunTransportPublishRoute route)
                => throw new NotSupportedException();

            TerunTransportSubscribeResult ITerunTransportSession.Subscribe(in TerunTransportSubscribeRoute route)
                => throw new NotSupportedException();

            void IDisposable.Dispose() => IsDisposed = true;
        }

        private sealed class OrdinaryDemandFixtureMapperSession : OrdinaryDemandFixtureSession, ITerunOrdinaryPayloadMapper
        {
            public OrdinaryDemandFixtureMapperSession(TerunTransportId id, ulong generation)
                : base(id, generation)
            {
            }

            string ITerunOrdinaryPayloadMapper.StableMapperId => Id.Value;

            bool ITerunOrdinaryPayloadMapper.TryMap(in TerunOrdinaryPayloadRequest request,
                out TerunOrdinaryPayloadContribution contribution, out string reason)
                => throw new NotSupportedException();
        }
    }
}
