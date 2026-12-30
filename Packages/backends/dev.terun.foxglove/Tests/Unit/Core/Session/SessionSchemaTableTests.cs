// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Core/Session
// Purpose: Schema-table state across snapshots, send failures, and channels without schemas.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core.Session
{
    /// <summary>Verifies the schema table kept for each foxglove.sdk.v1.1 client.</summary>
    [Trait("Domain", "Session")]
    public sealed class SessionSchemaTableTests
    {
        [Theory]
        [InlineData("json", "", null, "", null)]
        [InlineData("json", "a.Schema", null, "{}", "jsonschema")]
        [InlineData("protobuf", "a.Schema", null, "AA==", "protobuf")]
        [InlineData("json", "a.Schema", "custom", "{}", "custom")]
        [InlineData("json", "a.Schema", null, "", "")]
        [InlineData("custom", "a.Schema", null, "data", "")]
        public void SchemaEntryMatchesTheChannel(
            string encoding, string name, string schemaEncoding, string data, string expectedEncoding)
        {
            JObject message = null;
            new SessionSchemaTable().SendAdvertise(
                new[]
                {
                    new AdvertiseChannel
                    {
                        Id = 9, Topic = "/a", Encoding = encoding,
                        SchemaName = name, SchemaEncoding = schemaEncoding, Schema = data
                    }
                },
                json => message = JObject.Parse(json));

            var channel = Assert.Single(message["channels"]);
            if (expectedEncoding == null)
            {
                Assert.Null(message["schemas"]);
                Assert.Null(channel["schemaId"]);
                return;
            }

            var schema = Assert.Single(message["schemas"]);
            Assert.Equal((uint)channel["schemaId"], (uint)schema["id"]);
            Assert.Equal(name, (string)schema["name"]);
            Assert.Equal(expectedEncoding, (string)schema["encoding"]);
            Assert.Equal(data, (string)schema["data"]);
        }

        [Fact]
        public void TableDoesNotKeepSchemaTextAlive()
        {
            var table = new SessionSchemaTable();
            var schemas = SendUniqueSchemas(table);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.DoesNotContain(schemas, schema => schema.IsAlive);
            GC.KeepAlive(table);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference[] SendUniqueSchemas(SessionSchemaTable table)
            => Enumerable.Range(0, 20).Select(i =>
            {
                var channel = Channel(1, "/a", "a.Schema");
                channel.Schema = new string('x', 1000 + i);
                table.SendAdvertise(new[] { channel }, _ => { });
                return new WeakReference(channel.Schema);
            }).ToArray();

        [Fact]
        public void FailedRegistrationRollsBackAndResendsTheSchemaUnderANewId()
        {
            var transport = new TableTransport();
            using var session = new FoxgloveSession("table", transport);
            transport.Connect(1);
            transport.Sent.Clear();

            transport.FailNextAdvertise = true;
            Assert.Throws<InvalidOperationException>(() => session.RegisterChannel(Channel(1, "/a", "a.Schema")));
            Assert.Equal("unadvertise", (string)Assert.Single(transport.Sent)["op"]);

            transport.Sent.Clear();
            session.RegisterChannel(Channel(1, "/a", "a.Schema"));
            var advertise = Assert.Single(transport.Sent);
            Assert.Equal(2U, (uint)Assert.Single(advertise["schemas"])["id"]);
            Assert.Equal(2U, (uint)Assert.Single(advertise["channels"])["schemaId"]);
        }

        [Fact]
        public void ClientWithoutASnapshotReceivesNoChannelMessages()
        {
            var transport = new TableTransport();
            using var session = new FoxgloveSession("table", transport);

            session.RegisterChannel(Channel(1, "/a", "a.Schema"));
            Assert.Empty(transport.Sent);

            transport.Connect(1);
            Assert.Equal(new[] { "serverInfo", "advertise" }, transport.Sent.Select(message => (string)message["op"]));

            transport.Disconnect(1);
            transport.Sent.Clear();
            session.RegisterChannel(Channel(2, "/b", "b.Schema"));
            session.UnregisterChannel(1);
            Assert.Empty(transport.Sent);
        }

        [Fact]
        public void ClientThatDisconnectsDuringABroadcastDoesNotStopTheOthers()
        {
            var transport = new TableTransport();
            using var session = new FoxgloveSession("table", transport);
            transport.Connect(1);
            transport.Connect(2);
            transport.Sent.Clear();
            transport.DisconnectOnNextAdvertise = true;

            session.RegisterChannel(Channel(1, "/a", "a.Schema"));

            Assert.Equal(2, transport.Sent.Count);
            transport.Sent.Clear();
            session.RegisterChannel(Channel(2, "/b", "b.Schema"));
            Assert.Single(transport.Sent);
        }

        private static AdvertiseChannel Channel(uint id, string topic, string schemaName) => new()
        {
            Id = id, Topic = topic, Encoding = "json",
            SchemaName = schemaName, SchemaEncoding = "jsonschema", Schema = "{}"
        };

        /// <summary>Records what foxglove.sdk.v1.1 clients receive.</summary>
        private sealed class TableTransport : IFoxgloveTransport, ISubprotocolFoxgloveTransport
        {
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived { add { } remove { } }
            public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }

            public bool IsRunning => true;
            internal List<JObject> Sent { get; } = new();
            internal bool FailNextAdvertise { get; set; }
            internal bool DisconnectOnNextAdvertise { get; set; }

            internal void Connect(uint clientId) => OnClientConnected?.Invoke(clientId);
            internal void Disconnect(uint clientId) => OnClientDisconnected?.Invoke(clientId);

            public string GetSubprotocol(uint clientId) => Subprotocol.SdkV1_1;
            public void BroadcastTextExcept(string excludedSubprotocol, string json)
                => Assert.Equal(Subprotocol.SdkV1_1, excludedSubprotocol);

            public void SendText(uint clientId, string json)
            {
                var message = JObject.Parse(json);
                if ((string)message["op"] == "advertise")
                {
                    if (FailNextAdvertise)
                    {
                        FailNextAdvertise = false;
                        throw new InvalidOperationException("send failed");
                    }
                    if (DisconnectOnNextAdvertise)
                    {
                        DisconnectOnNextAdvertise = false;
                        Disconnect(clientId);
                    }
                }
                Sent.Add(message);
            }

            public void Start(string host, int port) { }
            public void Stop() { }
            public void Dispose() { }
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
            public void SendBinary(uint clientId, byte[] data) { }
        }
    }
}
