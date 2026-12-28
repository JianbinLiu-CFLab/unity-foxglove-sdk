using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.IO;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    /// <summary>Inactive Manager object with its own port and recording folder.</summary>
    internal sealed class TransportOutputHost : IDisposable
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.NonPublic;

        internal TransportOutputHost(string name, bool webSocket)
        {
            RecordingDirectory = Path.GetFullPath(Path.Combine(
                Application.dataPath, "..", "Temp", "TransportOutputs", Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(RecordingDirectory);
            Root = new GameObject(name);
            Root.SetActive(false);
            Manager = Root.AddComponent<FoxgloveManager>();
            SetPrivate(Manager, "_startOnEnable", false);
            SetPrivate(Manager, "_host", "127.0.0.1");
            SetPrivate(Manager, "_foxgloveOutputEnabled", webSocket);
            SetPrivate(Manager, "_enableRecording", webSocket);
            SetPrivate(Manager, "_recordingDirectory", RecordingDirectory);
        }

        internal GameObject Root { get; }
        internal FoxgloveManager Manager { get; }
        internal string RecordingDirectory { get; }

        internal void Select(params string[] publishTransportIds)
            => Manager.ConfigureTerunTransports(publishTransportIds, false, null);

        internal void Start()
        {
            Root.SetActive(true);
            SetPrivate(Manager, "_port", FreePort());
            Manager.StartServer();
        }

        internal List<McapMessage> ReadRecording(string topic)
        {
            using var file = File.OpenRead(Directory.GetFiles(RecordingDirectory, "*.mcap").Single());
            using var reader = new McapReader(file);
            var summary = reader.ReadSummary();
            var channel = summary.Channels.Single(candidate => candidate.Topic == topic).Id;
            return reader.ReadSequentialMessages(summary.DataSectionEndOffset)
                .Where(message => message.ChannelId == channel).ToList();
        }

        public void Dispose()
        {
            UnityEngine.Object.DestroyImmediate(Root);
            Directory.Delete(RecordingDirectory, true);
        }

        internal static void SetPrivate(object target, string name, object value)
            => Field(target, name).SetValue(target, value);

        internal static object GetPrivate(object target, string name) => Field(target, name).GetValue(target);

        internal static void InvokePrivate(object target, string name)
            => target.GetType().GetMethod(name, Members).Invoke(target, null);

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        private static FieldInfo Field(object target, string name)
        {
            for (var type = target.GetType(); type != null; type = type.BaseType)
            {
                var field = type.GetField(name, Members);
                if (field != null)
                    return field;
            }
            throw new MissingFieldException(target.GetType().FullName, name);
        }
    }
}
