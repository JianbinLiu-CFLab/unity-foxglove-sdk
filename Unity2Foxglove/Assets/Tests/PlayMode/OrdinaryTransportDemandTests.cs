using System;
using System.Collections;
using System.Reflection;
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
            Assert.That(manager.RegisterFoxRunTransportProvider(inherited),
                Is.EqualTo(FoxRunTransportRegistrationResult.Added));
            Assert.That(manager.RegisterFoxRunTransportProvider(explicitMapper),
                Is.EqualTo(FoxRunTransportRegistrationResult.Added));
            manager.ConfigureFoxRunTransports(new[] { inherited.Id.Value },
                subscriptionsEnabled: false, subscribeTransportId: null);
            _contractObject = new GameObject(nameof(ExplicitPublishTransportSource));
            _contractObject.AddComponent<ExplicitPublishTransportSource>().TransportId =
                explicitMapper.Id.Value;

            _managerObject.SetActive(true);
            yield return null;

            var session = manager.ActiveFoxRunTransportSession;
            Assert.That(session, Is.Not.Null);
            Assert.That(session.PublishTransportIds,
                Is.EquivalentTo(new[] { inherited.Id, explicitMapper.Id }));
            Assert.That(explicitMapper.Captured is IFoxRunOrdinaryPayloadMapper, Is.True);
            var request = new FoxRunOrdinaryPayloadRequest(
                "tests.ordinary-demand.publisher", "/tests/ordinary-demand", typeof(int).FullName,
                1, 1UL, 0UL, FoxRunDeliveryPolicy.ProviderDefault);
            Assert.That(manager.PublishOrdinaryTransports(in request).Matched, Is.Zero);
            Assert.That(manager.HasOrdinaryTransportDemand, Is.False,
                "A scene-explicit mapper must not create demand that inherited ordinary fan-out never serves.");
        }

        [UnityTest]
        public IEnumerator ReconfiguringDuringCaptureKeepsTheFrozenInheritedSelection()
        {
            var manager = CreateStoppedManager();
            var next = new FoxRunTransportId("tests.ordinary-demand.next");
            var provider = new OrdinaryDemandFixtureProvider(hasMapper: true,
                onCapture: () => manager.ConfigureFoxRunTransports(new[] { next.Value },
                    subscriptionsEnabled: false, subscribeTransportId: null));
            Assert.That(manager.RegisterFoxRunTransportProvider(provider),
                Is.EqualTo(FoxRunTransportRegistrationResult.Added));
            manager.ConfigureFoxRunTransports(new[] { provider.Id.Value },
                subscriptionsEnabled: false, subscribeTransportId: null);

            _managerObject.SetActive(true);
            yield return null;

            var session = manager.ActiveFoxRunTransportSession;
            Assert.That(session, Is.Not.Null);
            Assert.That(session.PublishTransportIds, Is.EqualTo(new[] { provider.Id }));
            Assert.That(manager.ConfiguredFoxRunPublishTransportIds, Is.EqualTo(new[] { next }));
            Assert.That(manager.HasOrdinaryTransportDemand, Is.True,
                "Ordinary routing must keep the inherited IDs frozen before Provider capture.");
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
            Assert.That(manager.RegisterFoxRunTransportProvider(provider),
                Is.EqualTo(FoxRunTransportRegistrationResult.Added));
            manager.ConfigureFoxRunTransports(new[] { provider.Id.Value },
                subscriptionsEnabled: false, subscribeTransportId: null);
            Assert.That(manager.ActiveFoxRunTransportSession, Is.Null);
            Assert.That(manager.HasOrdinaryTransportDemand, Is.False);

            _managerObject.SetActive(true);
            yield return null;

            Assert.That(manager.IsRunning, Is.False, "This fixture requires a stopped WebSocket server.");
            Assert.That(manager.LastFoxRunTransportSessionCaptureError, Is.Null);
            var session = manager.ActiveFoxRunTransportSession;
            Assert.That(session, Is.Not.Null);
            Assert.That(session.PublishTransportIds, Is.EqualTo(new[] { provider.Id }));
            Assert.That(session.PublishTransports, Has.Count.EqualTo(1));
            var captured = provider.Captured;
            Assert.That(captured, Is.Not.Null);
            Assert.That(session.PublishTransports[0], Is.SameAs(captured));
            Assert.That(captured is IFoxRunOrdinaryPayloadMapper, Is.EqualTo(hasMapper));
            Assert.That(captured.IsDisposed, Is.False);
            Assert.That(manager.HasOrdinaryTransportDemand, Is.EqualTo(hasMapper),
                "Ordinary transport demand must reflect the captured publish session while WebSocket is stopped.");

            manager.enabled = false;

            Assert.That(manager.ActiveFoxRunTransportSession, Is.Null);
            Assert.That(manager.HasOrdinaryTransportDemand, Is.False);
            Assert.That(captured.IsDisposed, Is.True);
        }

        private sealed class OrdinaryDemandFixtureProvider : IFoxRunTransportProvider
        {
            private readonly bool _hasMapper;
            private readonly Action _onCapture;

            public OrdinaryDemandFixtureProvider(
                bool hasMapper, string id = "tests.ordinary-demand", Action onCapture = null)
            {
                _hasMapper = hasMapper;
                _onCapture = onCapture;
                Id = new FoxRunTransportId(id);
            }

            public FoxRunTransportId Id { get; }
            public FoxRunTransportCapabilities Capabilities => FoxRunTransportCapabilities.Publish;
            public FoxRunTransportLifecycleState LifecycleState => FoxRunTransportLifecycleState.Available;
            public OrdinaryDemandFixtureSession Captured { get; private set; }

            bool IFoxRunTransportProvider.TryCaptureSession(
                ulong generation, out IFoxRunTransportSession session, out string reason)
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

        private class OrdinaryDemandFixtureSession : IFoxRunTransportSession
        {
            public OrdinaryDemandFixtureSession(FoxRunTransportId id, ulong generation)
            {
                Id = id;
                Generation = generation;
            }

            public FoxRunTransportId Id { get; }
            public FoxRunTransportCapabilities Capabilities => FoxRunTransportCapabilities.Publish;
            public ulong Generation { get; }
            public bool IsDisposed { get; private set; }

            FoxRunTransportPublishResult IFoxRunTransportSession.Publish(in FoxRunTransportPublishRoute route)
                => throw new NotSupportedException();

            FoxRunTransportSubscribeResult IFoxRunTransportSession.Subscribe(in FoxRunTransportSubscribeRoute route)
                => throw new NotSupportedException();

            void IDisposable.Dispose() => IsDisposed = true;
        }

        private sealed class OrdinaryDemandFixtureMapperSession : OrdinaryDemandFixtureSession, IFoxRunOrdinaryPayloadMapper
        {
            public OrdinaryDemandFixtureMapperSession(FoxRunTransportId id, ulong generation)
                : base(id, generation)
            {
            }

            string IFoxRunOrdinaryPayloadMapper.StableMapperId => Id.Value;

            bool IFoxRunOrdinaryPayloadMapper.TryMap(in FoxRunOrdinaryPayloadRequest request,
                out FoxRunOrdinaryPayloadContribution contribution, out string reason)
                => throw new NotSupportedException();
        }
    }
}
