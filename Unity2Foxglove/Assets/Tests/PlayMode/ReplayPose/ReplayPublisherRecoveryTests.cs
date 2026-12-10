using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using NUnit.Framework;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Unity2Foxglove.Tests.PlayMode
{
    [Category("ReplayPublisherRecovery")]
    public sealed class ReplayPublisherRecoveryTests
    {
        private const BindingFlags InstancePrivate = BindingFlags.Instance | BindingFlags.NonPublic;
        private const ulong FirstMessageNs = 100_000_000_000UL;
        private const ulong DamagedMessageNs = FirstMessageNs + 200_000_000UL;

        [Test]
        public void ReplayExitInsideUpdateReleasesPublisherSuppression()
        {
            Assert.That(Object.FindObjectsByType<FoxgloveManager>(FindObjectsSortMode.None), Is.Empty);
            var directory = Path.GetFullPath(Path.Combine(Application.dataPath, "../../build/plan222/m4-publisher-recovery"));
            Directory.CreateDirectory(directory);
            var recording = Path.Combine(directory, $"publisher-recovery-{Guid.NewGuid():N}.mcap");

            var root = new GameObject("Replay publisher recovery");
            try
            {
                WriteRecordingWithUnreadableReplayChunk(recording);
                root.SetActive(false);
                var manager = root.AddComponent<FoxgloveManager>();
                var publisher = root.AddComponent<FoxgloveSystemInfoPublisher>();
                SetPublisherRecoveryConfiguration(manager, "_port", ReservePublisherRecoveryPort());
                SetPublisherRecoveryConfiguration(manager, "_runInBackground", false);
                SetPublisherRecoveryConfiguration(manager, "_enableRecording", false);
                SetPublisherRecoveryConfiguration(manager, "_enableReplay", true);
                SetPublisherRecoveryConfiguration(manager, "_replayAutoPlay", false);
                SetPublisherRecoveryConfiguration(manager, "_disableLivePublishers", true);
                SetPublisherRecoveryConfiguration(manager, "_enablePlaybackControl", true);
                SetPublisherRecoveryConfiguration(manager, "_replayFilePath", recording);
                SetPublisherRecoveryConfiguration(manager, "_identityModeSource", SchemaIdentityModeSource.Override);
                SetPublisherRecoveryConfiguration(manager, "_identityModeOverride", SchemaIdentityMode.Off);
                SetPublisherRecoveryConfiguration(manager, "_startOnEnable", false);
                root.SetActive(true);
                manager.StartServer();

                Assert.That(manager.IsRunning, Is.True);
                Assert.That(manager.Runtime.ReplayEnabled, Is.True, manager.Runtime.ReplayStartFailureMessage);
                Assert.That(publisher.enabled, Is.True);
                Assert.That(PublisherRecoverySuppressed(publisher), Is.True);

                var seenClients = new List<uint>();
                manager.OnClientConnected += seenClients.Add;
                var forwarder = (Action<uint>)typeof(FoxgloveManager).GetField("_clientConnectedForwarder", InstancePrivate).GetValue(manager);
                Assert.That(forwarder, Is.Not.Null);
                const uint client = 51;
                forwarder(client);
                Assert.That(seenClients, Is.Empty);

                manager.Runtime.ReplayPlay();
                manager.Runtime.ApplyPlaybackCommand(0, 1f, true, DamagedMessageNs);
                Assert.That(manager.Runtime.ReplayEnabled, Is.True);
                var update = typeof(FoxgloveManager).GetMethod("Update", InstancePrivate);
                ((Action)update.CreateDelegate(typeof(Action), manager))();

                Assert.That(manager.Runtime.ReplayEnabled, Is.False);
                Assert.That(seenClients, Is.EqualTo(new[] { client }), "The same Update drains the queued client event");
                Assert.That(PublisherRecoverySuppressed(publisher), Is.False, "Manager Update releases the publisher's replay suppression");
                Assert.That(publisher.enabled, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(root);
                File.Delete(recording);
            }
        }

        private static void WriteRecordingWithUnreadableReplayChunk(string path)
        {
            using (var output = File.Create(path))
            using (var recorder = new McapRecorder(output, null, new McapWriterOptions { ChunkSizeBytes = 1, UseChunking = true }))
            {
                recorder.AddChannel(1, "/replay-recovery", "json", "", "", "");
                recorder.WriteMessage(1, FirstMessageNs, new byte[] { 1 });
                recorder.WriteMessage(1, DamagedMessageNs, new byte[] { 2 });
                recorder.WriteMessage(1, DamagedMessageNs + 200_000_000UL, new byte[] { 3 });
                recorder.Close();
            }

            using var recording = File.Open(path, FileMode.Open, FileAccess.ReadWrite);
            var chunks = new McapReader(recording).ReadSummary().ChunkIndexes;
            Assert.That(chunks, Has.Count.EqualTo(3));
            recording.Position = (long)chunks[1].ChunkStartOffset;
            recording.WriteByte(0);
        }

        private static bool PublisherRecoverySuppressed(FoxglovePublisherBase publisher)
            => (bool)typeof(FoxglovePublisherBase).GetProperty("IsReplaySuppressed", InstancePrivate).GetValue(publisher);

        private static void SetPublisherRecoveryConfiguration(FoxgloveManager manager, string field, object value)
            => typeof(FoxgloveManager).GetField(field, InstancePrivate).SetValue(manager, value);

        private static int ReservePublisherRecoveryPort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            try
            {
                listener.Start();
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            finally
            {
                listener.Stop();
            }
        }
    }
}
