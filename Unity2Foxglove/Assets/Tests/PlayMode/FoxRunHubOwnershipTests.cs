using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using UnityEngine;
using UnityEngine.TestTools;

namespace Unity2Foxglove.Tests.PlayMode
{
    [Category("FoxRunHubOwnership")]
    public sealed class FoxRunHubOwnershipTests
    {
        private readonly List<Behaviour> _suspendedHubs = new();
        private readonly List<GameObject> _objects = new();

        [UnityTearDown]
        public IEnumerator RestoreSceneHubs()
        {
            foreach (var obj in _objects)
            {
                obj.SetActive(false);
                UnityEngine.Object.Destroy(obj);
            }
            yield return null;
            foreach (var hub in _suspendedHubs)
                if (hub != null)
                    hub.enabled = true;
            _suspendedHubs.Clear();
            _objects.Clear();
        }

        [UnityTest]
        public IEnumerator HubHandoffPreservesBusSubscribersAndSinks()
        {
            SuspendSceneHubs<FoxgloveLogHub>();
            var first = TrackObject("FirstBusOwner").AddComponent<FoxgloveLogHub>();
            var second = TrackObject("NextBusOwner").AddComponent<FoxgloveLogHub>();
            var contract = new FoxTopicContract("/handoff", "Value", "json", "", "",
                FoxTopicVisibility.Exported, FoxTopicWriterPolicy.SingleWriter);
            Assert.IsTrue(FoxgloveLogHub.TryGetTopicBus(out var bus));
            Assert.IsTrue(FoxgloveLogHub.TryGetTopicSinkRouter(out var router));
            var received = 0;
            Action<FoxTopicEnvelope<int>> observer = _ => received++;
            var sink = new HandoffSink();
            bus.Subscribe(contract.Topic, observer);
            router.AddSink(sink);
            try
            {
                first.enabled = false;
                UnityEngine.Object.Destroy(first);
                yield return null;
                Assert.IsTrue(FoxgloveLogHub.TryGetTopicBus(out var activeBus));
                Assert.IsTrue(FoxgloveLogHub.TryGetTopicSinkRouter(out var activeRouter));
                Assert.AreSame(second.TopicBus, activeBus);
                Assert.IsTrue(activeRouter.Register(contract));
                activeBus.Publish(contract, 1, 7, "probe");
                activeRouter.Publish(contract, 1, new byte[] { 7 }, "probe");
                Assert.AreEqual(1, received);
                Assert.AreEqual(1, sink.Received);
                Assert.IsFalse(sink.Disposed);
                activeRouter.Unregister(contract.Topic);
            }
            finally
            {
                bus.Unsubscribe(contract.Topic, observer);
                router.RemoveSink(sink);
            }
        }

        private sealed class HandoffSink : IFoxTopicSink
        {
            public string Name => "handoff";
            public FoxTopicSinkCapabilities Capabilities => default;
            public int Received;
            public bool Disposed;
            public void Register(FoxTopicContract contract) { }
            public void Publish(FoxTopicContract contract, ulong time, byte[] payload, string origin) => Received++;
            public void Flush() { }
            void IDisposable.Dispose() => Disposed = true;
        }

        [UnityTest]
        public IEnumerator SingleOwnerStagesPublishesAndHandsOffAfterDisable()
        {
            SuspendSceneHubs<FoxgloveLogHub>();
            SuspendSceneHubs<FoxgloveInputHub>();
            var managerObject = TrackObject("FoxRunManager");
            managerObject.SetActive(false);
            var manager = managerObject.AddComponent<FoxgloveManager>();
            var portProbe = new TcpListener(IPAddress.Loopback, 0);
            portProbe.Start();
            var port = ((IPEndPoint)portProbe.LocalEndpoint).Port;
            portProbe.Stop();
            SetManagerOption(manager, "_port", port);
            SetManagerOption(manager, "_host", "127.0.0.1");
            SetManagerOption(manager, "_startOnEnable", true);
            manager.ConfigureFoxRunTransports(new[] { FoxgloveWebSocketTransport.Id }, true, FoxgloveWebSocketTransport.Id);
            var source = TrackObject("FoxRunSource").AddComponent<FoxRunHubProbeSource>();
            var first = TrackObject("FirstHub");
            first.AddComponent<FoxgloveLogHub>();
            first.AddComponent<FoxgloveInputHub>();
            var second = TrackObject("SecondHub");
            second.AddComponent<FoxgloveLogHub>();
            second.AddComponent<FoxgloveInputHub>();
            managerObject.SetActive(true);
            yield return null;
            yield return null;
            Assert.That(manager.IsRunning, Is.True);
            Assert.That(source.Acquired, Is.EqualTo(1));
            Assert.That(source.Publishes, Is.Positive);
            Assert.That(source.DuplicateFrames, Is.Zero);

            var forwarder = (Action<uint, uint, string, string, byte[]>)typeof(FoxgloveManager)
                .GetField("_clientMessageForwarder", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(manager);
            void DispatchByte(byte value) => forwarder(1, 1, FoxRunHubProbeSource.InputTopic, "json", new[] { value });
            int received = 0;
            manager.OnClientMessageWithEncoding += (_, _, _, _, _) => received++;
            DispatchByte(1);
            yield return null;
            yield return null;
            Assert.That(received, Is.EqualTo(1));
            Assert.That(source.Staged, Is.EqualTo(1));
            Assert.That(source.Applied, Is.EqualTo(new byte[] { 1 }));
            Assert.That(source.Released, Is.EqualTo(1));

            second.SetActive(false);
            var before = source.Publishes;
            yield return null;
            Assert.That(source.Publishes, Is.GreaterThan(before));
            Assert.That(source.Cleared, Is.Zero);
            second.SetActive(true);
            first.SetActive(false);
            yield return null;
            yield return null;
            Assert.That(source.Acquired, Is.EqualTo(2));
            Assert.That(source.Cleared, Is.EqualTo(1));
            Assert.That(source.DuplicateFrames, Is.Zero);
            before = source.Publishes;
            yield return null;
            Assert.That(source.Publishes, Is.GreaterThan(before));

            source.enabled = false;
            DispatchByte(2);
            yield return null;
            yield return null;
            Assert.That(received, Is.EqualTo(2));
            Assert.That(source.Staged, Is.EqualTo(1));
            Assert.That(source.Cleared, Is.EqualTo(2));
            source.enabled = true;
            var deadline = Time.realtimeSinceStartup + 5;
            while (source.Acquired == 2 && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(source.Acquired, Is.EqualTo(3));
            DispatchByte(3);
            yield return null;
            yield return null;
            Assert.That(received, Is.EqualTo(3));
            Assert.That(source.Applied, Is.EqualTo(new byte[] { 1, 3 }));
            Assert.That(source.Released, Is.EqualTo(2));
        }

        [Test]
        public void GeneratedProviderSelectionIsEvaluatedOncePerManagerPublish()
        {
            var managerObject = TrackObject("FoxRunProviderManager");
            managerObject.SetActive(false);
            var manager = managerObject.AddComponent<FoxgloveManager>();
            SetManagerOption(manager, "_startOnEnable", false);
            var accepted = new ChangingOwner("tests.accept", FoxRunTransportRouteResultState.Accepted);
            var rejected = new ChangingOwner("tests.reject", FoxRunTransportRouteResultState.Rejected);
            var failed = new ChangingOwner("tests.throw", FoxRunTransportRouteResultState.Failed);
            var ids = new List<string>();
            foreach (var provider in new[] { accepted, rejected, failed })
            {
                Assert.That(manager.RegisterFoxRunTransportProvider(provider), Is.EqualTo(FoxRunTransportRegistrationResult.Added));
                ids.Add(provider.Id.Value);
            }
            manager.ConfigureFoxRunTransports(ids, false, null);
            managerObject.SetActive(true);
            var source = new GeneratedProbe();
            var result = manager.PublishGeneratedTransports(source, 0, "/ownership", null, 42);
            Assert.That(result.Matched, Is.EqualTo(3));
            Assert.That(result.TargetResults.Count, Is.EqualTo(3));
            Assert.That(result.Accepted, Is.EqualTo(1));
            Assert.That(result.Rejected, Is.EqualTo(1));
            Assert.That(result.Failed, Is.EqualTo(1));
            foreach (var provider in new[] { accepted, rejected, failed })
            {
                Assert.That(provider.Decisions, Is.EqualTo(1));
                Assert.That(provider.Publications, Is.EqualTo(1));
                Assert.That(result.TargetResults, Has.Some.Matches<FoxRunGeneratedTransportTargetResult>(
                    row => row.TransportId.Equals(provider.Id) && row.State == provider.Result));
            }
            var empty = manager.PublishGeneratedTransports(source, 0, "/ownership", null, 43);
            Assert.That(empty.Matched, Is.Zero);
            Assert.That(empty.TargetResults, Is.Empty);
            foreach (var provider in new[] { accepted, rejected, failed })
            {
                Assert.That(provider.Decisions, Is.EqualTo(2));
                Assert.That(provider.Publications, Is.EqualTo(1));
            }
        }

        private sealed class GeneratedProbe : IFoxRunGeneratedTransportSource
        {
            public int FoxRunTransport_MemberCount => 0;
            public IFoxRunGeneratedMemberAccess FoxRunTransport_GetMember(int index)
                => throw new ArgumentOutOfRangeException(nameof(index));
            public ulong FoxRunTransport_GetCaptureSequence(int topicIndex) => 0;
        }

        private sealed class ChangingOwner : IFoxRunTransportProvider, IFoxRunTransportSession,
            IFoxRunGeneratedTransportSession, IFoxRunGeneratedTransportOwnership
        {
            internal ChangingOwner(string id, FoxRunTransportRouteResultState result)
            {
                Id = new FoxRunTransportId(id);
                Result = result;
            }

            public FoxRunTransportRouteResultState Result { get; }
            public int Decisions { get; private set; }
            public int Publications { get; private set; }
            public FoxRunTransportId Id { get; }
            public ulong Generation { get; private set; }
            public FoxRunTransportCapabilities Capabilities => FoxRunTransportCapabilities.Publish;
            public FoxRunTransportLifecycleState LifecycleState => FoxRunTransportLifecycleState.Available;
            public bool TryCaptureSession(ulong generation, out IFoxRunTransportSession session, out string reason)
            {
                Generation = generation;
                session = this;
                reason = string.Empty;
                return true;
            }
            public bool OwnsGeneratedTopic(in FoxRunGeneratedTransportPublishRequest request) => ++Decisions == 1;
            public FoxRunTransportPublishResult PublishGenerated(in FoxRunGeneratedTransportPublishRequest request)
            {
                Publications++;
                if (Result == FoxRunTransportRouteResultState.Failed)
                    throw new InvalidOperationException("probe failure");
                return Result == FoxRunTransportRouteResultState.Accepted
                    ? FoxRunTransportPublishResult.Accepted()
                    : FoxRunTransportPublishResult.Rejected("probe rejection");
            }
            public FoxRunTransportPublishResult Publish(in FoxRunTransportPublishRoute route)
                => throw new NotSupportedException();
            public FoxRunTransportSubscribeResult Subscribe(in FoxRunTransportSubscribeRoute route)
                => throw new NotSupportedException();
            void IDisposable.Dispose() { }
        }

        private void SuspendSceneHubs<T>() where T : Behaviour
        {
            foreach (var hub in Resources.FindObjectsOfTypeAll<T>())
            {
                if (hub.gameObject.scene.IsValid() && hub.isActiveAndEnabled)
                {
                    hub.enabled = false;
                    _suspendedHubs.Add(hub);
                }
            }
        }

        private GameObject TrackObject(string objectName)
        {
            var obj = new GameObject(objectName);
            _objects.Add(obj);
            return obj;
        }

        private static void SetManagerOption(FoxgloveManager manager, string name, object value)
            => typeof(FoxgloveManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(manager, value);
    }
}
