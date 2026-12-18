// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using UnityEngine;

namespace Unity.FoxgloveSDK.Rerun.Tests
{
    public sealed class EndpointIsolationTests
    {
        private GameObject _host;
        private FoxgloveManager _manager;
        private RerunTransportProvider _provider;
        private string _root;
        private readonly MirrorProbe _mirror = new MirrorProbe();

        [SetUp]
        public void PrepareEndpoints()
        {
            _root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            _host = new GameObject("Output isolation");
            _manager = _host.AddComponent<FoxgloveManager>();
            _provider = _host.AddComponent<RerunTransportProvider>();
            _provider.ConfigureFileOnly("independent", Path.Combine(_root, "capture.rrd"), shutdownTimeoutMilliseconds: 5000);
            _manager.ConfigureFoxRunTransports(new[] { FoxgloveWebSocketTransport.Id, _provider.Id.Value }, false, null);
            ConfigureManagerField("_recordingDirectory", _root);
            ConfigureManagerField("_enableRecording", true);
            _mirror.Received.Clear();
            _manager.SetMirrorSink(_mirror);
        }

        [TearDown]
        public void RetireEndpoints()
        {
            try { DisableManager(); }
            finally
            {
                UnityEngine.Object.DestroyImmediate(_host);
                Directory.Delete(_root, true);
            }
        }

        [Test]
        public void WebSocketStopPreservesGenerationAndOtherOutputs()
        {
            StartOnFreePort();
            var transport = CurrentOutput();
            Assert.That(PublishValue(1).Accepted, Is.EqualTo(1));
            _manager.StopServer();
            Assert.That(_manager.IsRunning, Is.False);
            Assert.That(CurrentOutput(), Is.SameAs(transport));
            Assert.That(PublishValue(2).Accepted, Is.EqualTo(1));
            DisableManager();
            Assert.That(transport.Diagnostics.Written, Is.EqualTo(2));
            Assert.That(transport.Diagnostics.IsRunning, Is.False);
        }

        [Test]
        public void PortConflictDoesNotRetireRerun()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.ExclusiveAddressUse = true;
            listener.Start();
            try
            {
                ConfigureManagerField("_port", ((IPEndPoint)listener.LocalEndpoint).Port);
                ConfigureManagerField("_enableRecording", false);
                var error = Assert.Catch(() => _manager.StartServer());
                Assert.That(error.GetBaseException(), Is.InstanceOf<SocketException>());
                Assert.That(_manager.IsRunning, Is.False);
                var transport = CurrentOutput();
                Assert.That(PublishValue(1).Accepted, Is.EqualTo(1));
                DisableManager();
                Assert.That(transport.Diagnostics.Written, Is.EqualTo(1));
            }
            finally { listener.Stop(); }
        }

        [Test]
        public void ManualEncodingsRemainOnTheInstalledMirrorAfterRerunStops()
        {
            StartOnFreePort();
            var transport = CurrentOutput();
            var snapshot = _manager.ActiveFoxRunTransportSession;
            _manager.PublishJson("/manual/json", "", new { distance = 42 }, 100);
            _manager.PublishMsgPack("/manual/message", new byte[] { 42 }, 101);
            Assert.That(transport.Diagnostics.Queued, Is.Zero);
            Assert.That(PublishValue(1).Accepted, Is.EqualTo(1));
            transport.Dispose();
            Assert.That(_manager.IsRunning, Is.True);
            Assert.That(_manager.ActiveFoxRunTransportSession, Is.SameAs(snapshot));
            Assert.That(PublishValue(2).Accepted, Is.Zero);
            _manager.PublishProto("/manual/proto", "foxglove.PointCloud", Array.Empty<byte>(), 102);
            Assert.That(_manager.GetMirrorSink(), Is.SameAs(_mirror));
            Assert.That(_mirror.Received, Is.EqualTo(new ulong[] { 100, 101, 102 }));
            _manager.StopServer();
            Assert.That(transport.Diagnostics.Written, Is.EqualTo(1));
            using var file = File.OpenRead(Directory.GetFiles(_root, "*.mcap").Single());
            using var mcap = new McapReader(file);
            var summary = mcap.ReadSummary();
            var ids = summary.Channels.Where(c => c.Topic.StartsWith("/manual/", StringComparison.Ordinal))
                .Select(c => c.Id).ToArray();
            Assert.That(ids.Length, Is.EqualTo(3));
            var times = mcap.ReadSequentialMessages(summary.DataSectionEndOffset)
                .Where(m => ids.Contains(m.ChannelId)).Select(m => m.LogTime).ToArray();
            Assert.That(times, Is.EqualTo(new ulong[] { 100, 101, 102 }));
        }

        [Test]
        public void PlayingRecordedDataSuppressesManualAndLiveRoutes()
        {
            StartOnFreePort();
            _manager.PublishJson("/manual/json", "", new { sample = 1 }, 1700000000000000123UL);
            _manager.PublishJson("/manual/json", "", new { sample = 2 }, 1700000000100000123UL);
            DisableManager();
            var mcap = Directory.GetFiles(_root, "*.mcap").Single();
            ConfigureManagerField("_enableRecording", false);
            ConfigureManagerField("_disableLivePublishers", true);
            ConfigureManagerField("_enableReplay", true);
            ConfigureManagerField("_replayFilePath", mcap);
            _mirror.Received.Clear();
            StartOnFreePort();
            Assert.That(_manager.SuppressLivePublishersForReplay, Is.True);
            Assert.That(_manager.HasOrdinaryTransportDemand, Is.False);
            var generated = new ReplaySource();
            var selection = new[] { _provider.Id.Value };
            Assert.That(_manager.PublishGeneratedTransports(generated, 0, "/generated", selection, 101).Matched, Is.Zero);
            var output = CurrentOutput();
            _manager.PublishJson("/manual/json", "", new { sample = 3 }, 1700000000200000123UL);
            _manager.PublishMsgPack("/manual/message", new byte[] { 42 }, 1700000000200000123UL);
            _manager.PublishProto("/manual/proto", "foxglove.PointCloud", Array.Empty<byte>(), 1700000000200000123UL);
            Assert.That(PublishValue(3).Accepted, Is.Zero);
            var request = new FoxRunOrdinaryPayloadRequest("replay", "/scalar", "double", 3d, 1003, 3,
                FoxRunDeliveryPolicy.ProviderDefault);
            Assert.That(_manager.PublishOrdinaryTransport(_provider.Id.Value, in request).State,
                Is.EqualTo(FoxRunTransportRouteResultState.Unavailable));
            Assert.That(_mirror.Received, Is.Empty);
            Assert.That(_manager.GetMirrorSink(), Is.SameAs(_mirror));
            DisableManager();
            Assert.That(output.Diagnostics.Queued, Is.Zero);
            Assert.That(output.Diagnostics.Written, Is.Zero);
            Assert.That(_manager.SuppressLivePublishersForReplay, Is.False);
            ConfigureManagerField("_enableReplay", false);
            StartOnFreePort();
            Assert.That(_manager.SuppressLivePublishersForReplay, Is.False);
            Assert.That(_manager.HasOrdinaryTransportDemand, Is.True);
            Assert.That(PublishValue(4).Accepted, Is.EqualTo(1));
            Assert.That(_manager.PublishGeneratedTransports(generated, 0, "/generated", selection, 105).Accepted,
                Is.EqualTo(1));
        }

        [Test]
        public void ReentryRetiresOldRecordingAndKeepsTwoManagersIndependent()
        {
            StartOnFreePort();
            var first = CurrentOutput();
            Assert.That(PublishValue(1).Accepted, Is.EqualTo(1));
            DisableManager();
            Assert.That(first.IsRunning, Is.False);
            StartOnFreePort();
            var second = CurrentOutput();
            Assert.That(second.Generation, Is.GreaterThan(first.Generation));
            Assert.That(second.RecordingPath, Is.Not.EqualTo(first.RecordingPath));
            var other = new GameObject("Second host");
            try
            {
                var peer = other.AddComponent<FoxgloveManager>();
                var peerProvider = other.AddComponent<RerunTransportProvider>();
                peerProvider.ConfigureFileOnly("peer", Path.Combine(_root, "capture.rrd"), shutdownTimeoutMilliseconds: 5000);
                typeof(FoxgloveManager).GetField("_foxgloveOutputEnabled", BindingFlags.Instance | BindingFlags.NonPublic)
                    .SetValue(peer, false);
                peer.ConfigureFoxRunTransports(new[] { peerProvider.Id.Value }, false, null);
                peer.StartServer();
                Assert.That(peer.ActiveFoxRunTransportSession.TryGetPublishTransport(peerProvider.Id, out var otherOutput), Is.True);
                var third = (RerunTransportSession)otherOutput;
                Assert.That(third.RecordingPath, Is.Not.EqualTo(second.RecordingPath));
                Assert.That(PublishValue(2).Accepted, Is.EqualTo(1));
                DisableManager();
                Assert.That(third.IsRunning, Is.True);
                Assert.That(peer.PublishOrdinaryTransports(new FoxRunOrdinaryPayloadRequest(
                    "peer", "/scalar", "double", 3d, 103, 3, FoxRunDeliveryPolicy.ProviderDefault)).Accepted, Is.EqualTo(1));
                typeof(FoxgloveManager).GetMethod("OnDisable", BindingFlags.NonPublic | BindingFlags.Instance)
                    .Invoke(peer, null);
                foreach (var output in new[] { first, second, third })
                {
                    Assert.That(output.Diagnostics.Written, Is.EqualTo(1));
                    using var read = File.Open(output.RecordingPath, FileMode.Open, FileAccess.Read, FileShare.None);
                    Assert.That(read.Length, Is.Positive);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(other); }
        }

        private void ConfigureManagerField(string name, object value)
            => typeof(FoxgloveManager).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(_manager, value);

        private void StartOnFreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            ConfigureManagerField("_port", ((IPEndPoint)listener.LocalEndpoint).Port);
            listener.Stop();
            _manager.StartServer();
            Assert.That(_manager.IsRunning, Is.True);
        }

        private void DisableManager()
            => typeof(FoxgloveManager).GetMethod("OnDisable", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(_manager, null);

        private FoxRunOrdinaryTransportFanoutResult PublishValue(ulong tick)
            => _manager.PublishOrdinaryTransports(new FoxRunOrdinaryPayloadRequest(
                "sensor", "/scalar", "double", 4.5d, 100 + tick, tick, FoxRunDeliveryPolicy.ProviderDefault));

        private RerunTransportSession CurrentOutput()
        {
            Assert.That(_manager.ActiveFoxRunTransportSession.TryGetPublishTransport(_provider.Id, out var session), Is.True);
            return (RerunTransportSession)session;
        }

        private sealed class ReplaySource : IFoxRunGeneratedTransportSource
        {
            public int FoxRunTransport_MemberCount => 1;
            public ulong FoxRunTransport_GetCaptureSequence(int topicIndex) => 1;
            public IFoxRunGeneratedMemberAccess FoxRunTransport_GetMember(int index)
                => new FoxRunGeneratedMemberAccess<double>("reading", "/generated", "double", FoxRunFlow.Publish,
                    null, null, (FoxRunEncoding)0, FoxRunDeliveryPolicy.ProviderDefault, () => 2d);
        }

        private sealed class MirrorProbe : IFoxgloveMirrorSink
        {
            internal readonly List<ulong> Received = new List<ulong>();
            public bool HasChannelDemand(AdvertiseChannel channel) => true;
            public void RegisterChannel(AdvertiseChannel channel) { }
            public void UnregisterChannel(uint channelId) { }
            public void Publish(AdvertiseChannel channel, ulong logTimeNs, byte[] payload)
            {
                if (channel.Topic.StartsWith("/manual/", StringComparison.Ordinal))
                    Received.Add(logTimeNs);
            }
        }
    }
}
