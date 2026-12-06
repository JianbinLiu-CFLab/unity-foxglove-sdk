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

        [UnityTearDown]
        public IEnumerator ReleaseOrdinaryTransportDemandFixture()
        {
            if (_managerObject != null)
            {
                _managerObject.SetActive(false);
                UnityEngine.Object.Destroy(_managerObject);
                _managerObject = null;
            }

            yield return null;
        }

        [UnityTest]
        public IEnumerator SelectedMapperHasDemandWhileWebSocketIsStopped()
            => VerifyStoppedWebSocketOrdinaryDemand(hasMapper: true);

        [UnityTest]
        public IEnumerator SelectedNonMapperHasNoOrdinaryDemandWhileWebSocketIsStopped()
            => VerifyStoppedWebSocketOrdinaryDemand(hasMapper: false);

        private IEnumerator VerifyStoppedWebSocketOrdinaryDemand(bool hasMapper)
        {
            _managerObject = new GameObject(nameof(OrdinaryTransportDemandTests));
            _managerObject.SetActive(false);
            var manager = _managerObject.AddComponent<FoxgloveManager>();
            var startOnEnable = typeof(FoxgloveManager).GetField(
                "_startOnEnable", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(startOnEnable, Is.Not.Null);
            startOnEnable.SetValue(manager, false);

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

            public OrdinaryDemandFixtureProvider(bool hasMapper) => _hasMapper = hasMapper;

            public FoxRunTransportId Id { get; } = new FoxRunTransportId("tests.ordinary-demand");
            public FoxRunTransportCapabilities Capabilities => FoxRunTransportCapabilities.Publish;
            public FoxRunTransportLifecycleState LifecycleState => FoxRunTransportLifecycleState.Available;
            public OrdinaryDemandFixtureSession Captured { get; private set; }

            bool IFoxRunTransportProvider.TryCaptureSession(
                ulong generation, out IFoxRunTransportSession session, out string reason)
            {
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
