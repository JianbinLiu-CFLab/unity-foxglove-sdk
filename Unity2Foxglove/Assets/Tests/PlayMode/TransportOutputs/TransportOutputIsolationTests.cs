using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas.Imu;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Unity2Foxglove.Tests.PlayMode
{
    [Category("TransportOutputs")]
    public sealed class TransportOutputIsolationTests
    {
        private const string ManualTopicPrefix = "/manual/";

        [Test]
        public void StoppedWebSocketServerLeavesTheOtherOutputRunning()
        {
            using var host = new TransportOutputHost("output-isolation", webSocket: true);
            var probe = AddProbe(host);
            host.Start();
            Assert.That(host.Manager.IsRunning, Is.True);
            var output = probe.Current;
            Assert.That(PublishValue(host.Manager, 1).Accepted, Is.EqualTo(1));

            host.Manager.StopServer();

            Assert.That(host.Manager.IsRunning, Is.False);
            Assert.That(CapturedOutput(host.Manager, probe), Is.SameAs(output));
            Assert.That(PublishValue(host.Manager, 2).Accepted, Is.EqualTo(1));
            Assert.That(output.Samples.Select(sample => sample.Time), Is.EqualTo(new ulong[] { 101, 102 }));
            host.Root.SetActive(false);
            Assert.That(output.IsDisposed, Is.True);
            Assert.That(host.Manager.ActiveTerunTransportSession, Is.Null);
        }

        [Test]
        public void BusyWebSocketPortLeavesTheOtherOutputRunning()
        {
            using var host = new TransportOutputHost("output-busy-port", webSocket: true);
            var probe = AddProbe(host);
            TransportOutputHost.SetPrivate(host.Manager, "_enableRecording", false);
            var occupied = new TcpListener(IPAddress.Loopback, 0) { ExclusiveAddressUse = true };
            occupied.Start();
            try
            {
                host.Root.SetActive(true);
                TransportOutputHost.SetPrivate(host.Manager, "_port", ((IPEndPoint)occupied.LocalEndpoint).Port);
                var error = Assert.Catch(() => host.Manager.StartServer());
                Assert.That(error.GetBaseException(), Is.InstanceOf<SocketException>());
            }
            finally
            {
                occupied.Stop();
            }

            Assert.That(host.Manager.IsRunning, Is.False);
            Assert.That(CapturedOutput(host.Manager, probe).IsDisposed, Is.False);
            Assert.That(PublishValue(host.Manager, 1).Accepted, Is.EqualTo(1));
            Assert.That(probe.Current.Samples, Has.Count.EqualTo(1));
        }

        [Test]
        public void ManualMessagesOnlyReachTheWebSocketSideAndSurviveTheOtherOutput()
        {
            using var host = new TransportOutputHost("output-manual", webSocket: true);
            var probe = AddProbe(host);
            var mirror = new ManualTopicMirror();
            host.Manager.SetMirrorSink(mirror);
            host.Start();
            var output = probe.Current;
            var session = host.Manager.ActiveTerunTransportSession;
            host.Manager.PublishJson("/manual/json", "", new { distance = 42 }, 100);
            host.Manager.PublishMsgPack("/manual/message", new byte[] { 42 }, 101);
            Assert.That(output.Samples, Is.Empty);
            Assert.That(PublishValue(host.Manager, 1).Accepted, Is.EqualTo(1));

            output.Dispose();

            Assert.That(host.Manager.IsRunning, Is.True);
            Assert.That(host.Manager.ActiveTerunTransportSession, Is.SameAs(session));
            Assert.That(PublishValue(host.Manager, 2).Accepted, Is.Zero);
            host.Manager.PublishProto("/manual/proto", "foxglove.PointCloud", Array.Empty<byte>(), 102);
            Assert.That(host.Manager.GetMirrorSink(), Is.SameAs(mirror));
            Assert.That(mirror.Times, Is.EqualTo(new ulong[] { 100, 101, 102 }));
            Assert.That(output.Samples, Has.Count.EqualTo(1));
            host.Manager.StopServer();
            Assert.That(host.ReadRecording("/manual/json").Select(message => message.LogTime), Is.EqualTo(new ulong[] { 100 }));
            Assert.That(host.ReadRecording("/manual/message").Select(message => message.LogTime), Is.EqualTo(new ulong[] { 101 }));
            Assert.That(host.ReadRecording("/manual/proto").Select(message => message.LogTime), Is.EqualTo(new ulong[] { 102 }));
        }

        [Test]
        public void ReplayStopsManualAndLivePublishingUntilItEnds()
        {
            const ulong start = 1_700_000_000_000_000_123UL;
            using var host = new TransportOutputHost("output-replay", webSocket: true);
            var probe = AddProbe(host);
            var mirror = new ManualTopicMirror();
            host.Manager.SetMirrorSink(mirror);
            host.Start();
            host.Manager.PublishJson("/manual/json", "", new { sample = 1 }, start);
            host.Manager.PublishJson("/manual/json", "", new { sample = 2 }, start + 100_000_000UL);
            host.Root.SetActive(false);
            var recording = Directory.GetFiles(host.RecordingDirectory, "*.mcap").Single();
            TransportOutputHost.SetPrivate(host.Manager, "_enableRecording", false);
            TransportOutputHost.SetPrivate(host.Manager, "_disableLivePublishers", true);
            TransportOutputHost.SetPrivate(host.Manager, "_enableReplay", true);
            TransportOutputHost.SetPrivate(host.Manager, "_replayFilePath", recording);
            mirror.Times.Clear();
            var generated = new ConstantSource();

            host.Start();

            Assert.That(host.Manager.SuppressLivePublishersForReplay, Is.True);
            Assert.That(host.Manager.HasOrdinaryTransportDemand, Is.False);
            host.Manager.PublishJson("/manual/json", "", new { sample = 3 }, start + 200_000_000UL);
            host.Manager.PublishMsgPack("/manual/message", new byte[] { 42 }, start + 200_000_000UL);
            host.Manager.PublishProto("/manual/proto", "foxglove.PointCloud", Array.Empty<byte>(), start + 200_000_000UL);
            Assert.That(mirror.Times, Is.Empty);
            Assert.That(PublishValue(host.Manager, 3).Matched, Is.Zero);
            Assert.That(host.Manager.PublishGeneratedTransports(generated, 0, ConstantSource.Topic, null, 101).Matched, Is.Zero);
            var request = OrdinaryValue(4);
            Assert.That(host.Manager.PublishOrdinaryTransport(probe.Id.Value, in request).State,
                Is.EqualTo(TerunTransportRouteResultState.Unavailable));
            Assert.That(probe.Current.Samples, Is.Empty);

            host.Root.SetActive(false);
            Assert.That(host.Manager.SuppressLivePublishersForReplay, Is.False);
            TransportOutputHost.SetPrivate(host.Manager, "_enableReplay", false);
            host.Start();

            Assert.That(host.Manager.HasOrdinaryTransportDemand, Is.True);
            Assert.That(PublishValue(host.Manager, 5).Accepted, Is.EqualTo(1));
            Assert.That(host.Manager.PublishGeneratedTransports(generated, 0, ConstantSource.Topic, null, 106).Accepted,
                Is.EqualTo(1));
            host.Manager.PublishJson("/manual/json", "", new { sample = 4 }, start);
            Assert.That(mirror.Times, Is.EqualTo(new[] { start }));
            Assert.That(probe.Current.Samples.Select(sample => sample.Time), Is.EqualTo(new ulong[] { 105, 106 }));
        }

        [Test]
        public void ReenabledManagerStartsANewSessionAndManagersStayIndependent()
        {
            using var host = new TransportOutputHost("output-first-manager", webSocket: true);
            using var peer = new TransportOutputHost("output-second-manager", webSocket: false);
            var probe = AddProbe(host);
            var peerProbe = AddProbe(peer, webSocket: false);
            host.Start();
            var first = probe.Current;
            Assert.That(PublishValue(host.Manager, 1).Accepted, Is.EqualTo(1));
            host.Root.SetActive(false);
            Assert.That(first.IsDisposed, Is.True);

            host.Start();
            peer.Start();
            var second = probe.Current;
            Assert.That(second, Is.Not.SameAs(first));
            Assert.That(second.Generation, Is.GreaterThan(first.Generation));
            Assert.That(PublishValue(host.Manager, 2).Accepted, Is.EqualTo(1));
            host.Root.SetActive(false);

            Assert.That(second.IsDisposed, Is.True);
            Assert.That(peerProbe.Current.IsDisposed, Is.False);
            Assert.That(PublishValue(peer.Manager, 3).Accepted, Is.EqualTo(1));
            Assert.That(PublishValue(host.Manager, 4).Matched, Is.Zero);
            Assert.That(first.Samples.Select(sample => sample.Time), Is.EqualTo(new ulong[] { 101 }));
            Assert.That(second.Samples.Select(sample => sample.Time), Is.EqualTo(new ulong[] { 102 }));
            Assert.That(peerProbe.Current.Samples.Select(sample => sample.Time), Is.EqualTo(new ulong[] { 103 }));
        }

        [UnityTest]
        public IEnumerator UnloadedSceneReleasesItsOutput()
        {
            var scene = SceneManager.CreateScene("output-scene-" + Guid.NewGuid().ToString("N"));
            var host = new TransportOutputHost("output-scene-manager", webSocket: false);
            try
            {
                SceneManager.MoveGameObjectToScene(host.Root, scene);
                var probe = AddProbe(host, webSocket: false);
                for (var enabled = 1; enabled <= 3; enabled++)
                {
                    host.Root.SetActive(true);
                    yield return null;
                    Assert.That(host.Manager.IsRunning, Is.False);
                    Assert.That(probe.Sessions, Has.Count.EqualTo(enabled));
                    Assert.That(PublishValue(host.Manager, (ulong)enabled).Accepted, Is.EqualTo(1));
                    if (enabled < 3)
                        host.Root.SetActive(false);
                }

                yield return SceneManager.UnloadSceneAsync(scene);

                Assert.That(host.Root == null, Is.True);
                Assert.That(probe.Sessions.All(session => session.IsDisposed), Is.True);
                Assert.That(probe.Sessions.Select(session => session.Generation), Is.Ordered.Ascending);
                Assert.That(probe.Sessions.Select(session => session.Generation), Is.Unique);
            }
            finally
            {
                host.Dispose();
                if (scene.IsValid() && scene.isLoaded)
                    SceneManager.UnloadSceneAsync(scene);
            }
        }

        [Test]
        public void InboundFramesReachTheOutputWithoutAWebSocketServer()
        {
            using var host = new TransportOutputHost("output-ingress", webSocket: false);
            var probe = AddProbe(host, webSocket: false);
            host.Start();
            Assert.That(host.Manager.IsRunning, Is.False);
            var session = host.Manager.ActiveTerunTransportSession;
            Assert.That(session.PublishTransportIds, Is.EqualTo(new[] { probe.Id }));
            var router = new TerunIngressRouter(new TerunTransportId("ros2.native"),
                new TerunTransportId("unity2foxglove.r2fu"));
            var imu = new ImuNativeFrame(55, "robot", System.Numerics.Vector3.UnitX,
                System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity, false, true, false);

            Assert.That(router.Publish(session, "/imu", imu).AllAccepted, Is.True, router.LastError);
            host.Root.SetActive(false);
            Assert.That(router.Publish(session, "/imu", imu).Matched, Is.Zero);
            Assert.That(router.Publish(host.Manager.ActiveTerunTransportSession, "/imu", imu).Matched, Is.Zero);

            Assert.That(probe.Current.IngressFrames, Has.Count.EqualTo(1));
            Assert.That(probe.Current.IngressFrames[0].Imu, Is.SameAs(imu));
            Assert.That(probe.Current.IngressFrames[0].Generation, Is.EqualTo(probe.Current.Generation));
        }

        private static TransportOutputProbe AddProbe(TransportOutputHost host, bool webSocket = true)
        {
            var probe = new TransportOutputProbe();
            host.Manager.RegisterTerunTransportProvider(probe);
            if (webSocket)
                host.Select(FoxgloveWebSocketTransport.Id, probe.Id.Value);
            else
                host.Select(probe.Id.Value);
            return probe;
        }

        private static TransportOutputSession CapturedOutput(FoxgloveManager manager, TransportOutputProbe probe)
        {
            Assert.That(manager.ActiveTerunTransportSession.TryGetPublishTransport(probe.Id, out var session), Is.True);
            return (TransportOutputSession)session;
        }

        private static TerunOrdinaryPayloadRequest OrdinaryValue(ulong tick)
            => new TerunOrdinaryPayloadRequest("sensor", "/scalar", "double", 4.5d, 100 + tick, tick,
                TerunDeliveryPolicy.ProviderDefault);

        private static TerunOrdinaryTransportFanoutResult PublishValue(FoxgloveManager manager, ulong tick)
        {
            var request = OrdinaryValue(tick);
            return manager.PublishOrdinaryTransports(in request);
        }

        private sealed class ConstantSource : ITerunGeneratedTransportSource
        {
            internal const string Topic = "/generated";
            public int TerunTransport_MemberCount => 1;
            public ulong TerunTransport_GetCaptureSequence(int topicIndex) => 1;
            public ITerunGeneratedMemberAccess TerunTransport_GetMember(int index)
                => new TerunGeneratedMemberAccess<double>("reading", Topic, "double", TerunFlow.Publish,
                    null, null, (TerunEncoding)0, TerunDeliveryPolicy.ProviderDefault, () => 2d);
        }

        private sealed class ManualTopicMirror : IFoxgloveMirrorSink
        {
            internal List<ulong> Times { get; } = new List<ulong>();
            public bool HasChannelDemand(AdvertiseChannel channel) => true;
            public void RegisterChannel(AdvertiseChannel channel) { }
            public void UnregisterChannel(uint channelId) { }
            public void Publish(AdvertiseChannel channel, ulong logTimeNs, byte[] payload)
            {
                if (channel.Topic.StartsWith(ManualTopicPrefix, StringComparison.Ordinal))
                    Times.Add(logTimeNs);
            }
        }
    }
}
