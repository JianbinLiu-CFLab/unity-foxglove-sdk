using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    [Category("TransportOutputs")]
    public sealed class GeneratedCaptureSharingTests
    {
        private readonly List<FoxgloveLogHub> _pausedHubs = new List<FoxgloveLogHub>();

        [SetUp]
        public void PauseSceneHubs()
        {
            foreach (var hub in Resources.FindObjectsOfTypeAll<FoxgloveLogHub>())
            {
                if (!hub.gameObject.scene.IsValid() || !hub.isActiveAndEnabled)
                    continue;
                hub.enabled = false;
                _pausedHubs.Add(hub);
            }
        }

        [TearDown]
        public void ResumeSceneHubs()
        {
            foreach (var hub in _pausedHubs)
                if (hub != null)
                    hub.enabled = true;
            _pausedHubs.Clear();
        }

        [TestCase(true, true)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void OneTriggerReadsTheFieldOnceForAllSelectedOutputs(bool webSocket, bool other)
        {
            using var host = new TransportOutputHost("capture-sharing", webSocket);
            var source = AddSource<SharedCaptureSource>(host);
            var probe = new TransportOutputProbe();
            host.Manager.RegisterTerunTransportProvider(probe);
            host.Select(new[] { webSocket ? FoxgloveWebSocketTransport.Id : null, other ? probe.Id.Value : null }
                .Where(id => id != null).ToArray());
            host.Start();
            Assert.That(host.Manager.IsRunning, Is.EqualTo(webSocket));

            for (var trigger = 1; trigger <= 2; trigger++)
            {
                Assert.That(FoxgloveLogHub.Trigger(source, 0), Is.True);
                Assert.That(source.Reads, Is.EqualTo(trigger));
            }

            host.Root.SetActive(false);
            Assert.That(probe.Sessions, Has.Count.EqualTo(other ? 1 : 0));
            if (other)
            {
                Assert.That(probe.Current.Samples.Select(sample => sample.Value), Is.EqualTo(new object[] { 1, 2 }));
                Assert.That(probe.Current.Samples.Select(sample => sample.Sequence), Is.EqualTo(new ulong[] { 0, 1 }));
            }
            if (!webSocket)
            {
                Assert.That(Directory.GetFiles(host.RecordingDirectory, "*.mcap"), Is.Empty);
                return;
            }
            var recorded = host.ReadRecording(SharedCaptureSource.Topic);
            Assert.That(recorded.Select(message => ReadValues(message.Data).SharedValue), Is.EqualTo(new[] { 1, 2 }));
            if (other)
            {
                Assert.That(recorded.Select(message => message.LogTime),
                    Is.EqualTo(probe.Current.Samples.Select(sample => sample.Time)));
                Assert.That(recorded.Select(message => (ulong)message.Sequence),
                    Is.EqualTo(probe.Current.Samples.Select(sample => sample.Sequence)));
            }
        }

        [Test]
        public void FailedOutputDoesNotCostTheOthersACaptureOrASecondRead()
        {
            using var host = new TransportOutputHost("capture-failure", webSocket: true);
            var source = AddSource<SharedCaptureSource>(host);
            var failing = new TransportOutputProbe("tests.output.failing") { FailPublishes = true };
            var healthy = new TransportOutputProbe();
            host.Manager.RegisterTerunTransportProvider(failing);
            host.Manager.RegisterTerunTransportProvider(healthy);
            host.Select(FoxgloveWebSocketTransport.Id, failing.Id.Value, healthy.Id.Value);
            host.Start();

            Assert.That(FoxgloveLogHub.Trigger(source, 0), Is.True);
            Assert.That(FoxgloveLogHub.Trigger(source, 0), Is.True);

            Assert.That(source.Reads, Is.EqualTo(2));
            host.Root.SetActive(false);
            Assert.That(failing.Current.PublishAttempts, Is.EqualTo(2));
            Assert.That(failing.Current.Samples, Is.Empty);
            Assert.That(healthy.Current.Samples.Select(sample => sample.Value), Is.EqualTo(new object[] { 1, 2 }));
            Assert.That(host.ReadRecording(SharedCaptureSource.Topic)
                .Select(message => ReadValues(message.Data).SharedValue), Is.EqualTo(new[] { 1, 2 }));
        }

        [Test]
        public void TopicThatNamesItsOutputsDoesNotBringTheOthersAlong()
        {
            using var host = new TransportOutputHost("capture-explicit", webSocket: true);
            var shared = AddSource<SharedCaptureSource>(host);
            var named = host.Root.AddComponent<ExplicitCaptureSource>();
            var inheritedOutput = new TransportOutputProbe();
            var namedOutput = new TransportOutputProbe(TransportOutputProbe.ExplicitId);
            host.Manager.RegisterTerunTransportProvider(inheritedOutput);
            host.Manager.RegisterTerunTransportProvider(namedOutput);
            host.Select(FoxgloveWebSocketTransport.Id, inheritedOutput.Id.Value);
            host.Start();

            Assert.That(FoxgloveLogHub.Trigger(shared, 0), Is.True);
            Assert.That(FoxgloveLogHub.Trigger(named, 0), Is.True);

            Assert.That(shared.Reads, Is.EqualTo(1));
            Assert.That(named.Reads, Is.EqualTo(1));
            host.Root.SetActive(false);
            Assert.That(inheritedOutput.Current.Samples.Select(sample => sample.Topic),
                Is.EqualTo(new[] { SharedCaptureSource.Topic }));
            var delivered = namedOutput.Current.Samples.Single();
            Assert.That(delivered.Topic, Is.EqualTo(ExplicitCaptureSource.Topic));
            Assert.That(delivered.Value, Is.EqualTo(1));
            var recorded = host.ReadRecording(ExplicitCaptureSource.Topic).Single();
            Assert.That(ReadValues(recorded.Data).ExplicitValue, Is.EqualTo(1));
            Assert.That(recorded.LogTime, Is.EqualTo(delivered.Time));
            Assert.That(recorded.Sequence, Is.EqualTo(delivered.Sequence));
        }

        private static T AddSource<T>(TransportOutputHost host) where T : Component
        {
            var hub = host.Root.AddComponent<FoxgloveLogHub>();
            TransportOutputHost.SetPrivate(hub, "_manager", host.Manager);
            TransportOutputHost.SetPrivate(hub, "_enableFallbackSceneScan", false);
            return host.Root.AddComponent<T>();
        }

        private static CapturedValues ReadValues(byte[] json)
            => JsonUtility.FromJson<CapturedValues>(Encoding.UTF8.GetString(json));

        [Serializable]
        private sealed class CapturedValues
        {
            public int SharedValue = -1;
            public int ExplicitValue = -1;
        }
    }
}
