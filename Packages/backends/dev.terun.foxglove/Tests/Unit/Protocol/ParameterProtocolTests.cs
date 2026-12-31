// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Protocol
// Purpose: Parameter store, ownership, subscription, and unset protocol tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Domain", "Protocol")]
    public sealed partial class ParameterProtocolTests
    {
        [Fact]
                public void ParameterStoreRegisterGet()
                {
                    var store = new FoxgloveParameterStore();
                    store.Register("/speed", 100, "number", true);
                    var p = store.GetWireParameter("/speed");
                    Assert.True(p != null, "Get registered param");
                    Assert.True((int)p.Value == 100, "value correct");

                    var all = store.GetAllWireParameters();
                    Assert.True(all.Count == 1, "GetAll returns one param");
                }

        [Fact]
                public void ParameterOwnedRegistrationCannotRemoveReplacement()
                {
                    var store = new FoxgloveParameterStore();
                    var first = store.RegisterOwned("/shared", new JValue(1), "number", true);
                    var second = store.RegisterOwned("/shared", new JValue(2), "number", true);

                    first.Dispose();

                    Assert.Equal(2, store.GetWireParameter("/shared").Value.Value<int>());

                    second.Dispose();
                    Assert.Null(store.GetWireParameter("/shared"));
                }

        [Fact]
                public void ParameterOwnedReleaseClearsClientUnsetMarker()
                {
                    var store = new FoxgloveParameterStore();
                    var lease = store.RegisterOwned("/owned", new JValue(1), "number", true);

                    Assert.True(store.TrySetFromClientAllowUnset("/owned", JValue.CreateNull()));
                    Assert.True(store.WasUnsetByClient("/owned"));
                    Assert.True(store.UnregisterOwned(lease));
                    Assert.False(store.WasUnsetByClient("/owned"));
                }

        [Fact]
                public void StaleOwnedReleaseDoesNotClearReplacementClientUnsetMarker()
                {
                    var store = new FoxgloveParameterStore();
                    var first = store.RegisterOwned("/replacement", new JValue(1), "number", true);
                    Assert.True(store.TrySetFromClientAllowUnset("/replacement", JValue.CreateNull()));

                    var second = store.RegisterOwned("/replacement", new JValue(2), "number", true);
                    Assert.True(store.TrySetFromClientAllowUnset("/replacement", JValue.CreateNull()));

                    Assert.False(store.UnregisterOwned(first));
                    Assert.True(store.WasUnsetByClient("/replacement"));

                    Assert.True(store.UnregisterOwned(second));
                    Assert.False(store.WasUnsetByClient("/replacement"));
                }

        [Fact]
                public void ParameterRegistrationSnapshotsScalarValues()
                {
                    var store = new FoxgloveParameterStore();
                    var number = new JValue(1);
                    var text = new JValue("before");
                    var flag = new JValue(true);

                    store.Register("/number", number, "number", true);
                    store.Register("/text", text, "string", true);
                    store.Register("/flag", flag, "boolean", true);

                    number.Value = 9;
                    text.Value = "after";
                    flag.Value = false;

                    Assert.Equal(1, store.GetWireParameter("/number").Value.Value<int>());
                    Assert.Equal("before", store.GetWireParameter("/text").Value.Value<string>());
                    Assert.True(store.GetWireParameter("/flag").Value.Value<bool>());

                    var clientValue = new JValue(4);
                    Assert.True(store.TrySetFromClient("/number", clientValue));
                    clientValue.Value = 8;
                    Assert.Equal(4, store.GetWireParameter("/number").Value.Value<int>());
                }

        [Fact]
                public void ParameterSetFromClient()
                {
                    var store = new FoxgloveParameterStore();
                    store.Register("/speed", 100, "number", true);
                    store.Register("/readonly", 5, "number", false);

                    Assert.True(store.TrySetFromClient("/speed", 200), "writable param changed");
                    Assert.True(!store.TrySetFromClient("/readonly", 10), "readonly param rejected");
                    Assert.True(!store.TrySetFromClient("/unknown", 1), "unknown param rejected");

                    Assert.True((int)store.GetWireParameter("/speed").Value == 200, "value updated");
                    Assert.True((int)store.GetWireParameter("/readonly").Value == 5, "readonly unchanged");
                }

        [Fact]
                public void ParameterStoreSupportsExtendedTypesAndUnset()
                {
                    var store = new FoxgloveParameterStore();
                    store.Register("/bytes", "AQID", "byte_array", true);
                    store.Register("/double", 1.25, "float64", true);
                    store.Register("/doubles", new JArray(1, 2.5), "float64_array", true);
                    store.Register("/flags", new JArray(true, false), "boolean[]", true);
                    store.Register("/names", new JArray("left", "right"), "string[]", true);

                    Assert.Equal("AQID", store.GetWireParameter("/bytes").Value.Value<string>());
                    Assert.Equal(1.25d, store.GetWireParameter("/double").Value.Value<double>());
                    Assert.Equal("float64_array", store.GetWireParameter("/doubles").Type);
                    Assert.Equal(new JArray(1d, 2.5d), store.GetWireParameter("/doubles").Value);
                    Assert.Equal(new JArray(true, false), store.GetWireParameter("/flags").Value);
                    Assert.Equal(new JArray("left", "right"), store.GetWireParameter("/names").Value);

                    Assert.True(store.TrySetFromClient("/double", new JValue(3.5)));
                    Assert.Equal(3.5d, store.GetWireParameter("/double").Value.Value<double>());
                    Assert.True(store.TrySetFromClientAllowUnset("/bytes", JValue.CreateNull()));
                    Assert.Null(store.GetWireParameter("/bytes"));
                    store.Register("/bytes", "AQID", "byte_array", true);
                    Assert.False(store.TrySetFromClient("/bytes", JValue.CreateNull()));
                    Assert.Equal("AQID", store.GetWireParameter("/bytes").Value.Value<string>());
                }

        [Fact]
                public void ParameterSubscribeUnsubscribe()
                {
                    var fake = new FakeTransport();
                    var session = new FoxgloveSession("Test", fake);
                    session.Parameters.Register("/speed", 100, "number", true);
                    fake.SimulateConnect(1);

                    fake.SimulateText(1, "{\"op\":\"subscribeParameterUpdates\",\"parameterNames\":[]}");
                    Assert.True(session.Parameters.TrySetFromClient("/speed", 200), "param change successful");
                    fake.SentTexts(1).Clear();
                    fake.SimulateText(1, "{\"op\":\"getParameters\",\"parameterNames\":[],\"id\":\"r1\"}");
                    var response = fake.SentTexts(1).Last();
                    var obj = JObject.Parse(response);
                    Assert.True(obj["id"]?.ToString() == "r1", "getParameters id roundtrip");
                    Assert.True(obj["parameters"]?[0]?["value"]?.Value<int>() == 200, "getParameters returns current value");

                    fake.SimulateText(1, "{\"op\":\"unsubscribeParameterUpdates\",\"parameterNames\":[]}");
                    Assert.True(true, "unsubscribeParameterUpdates does not throw");
                }

        [Fact]
                public void SetParametersNullUnsetsWritableEntry()
                {
                    var fake = new FakeTransport();
                    var session = new FoxgloveSession("Test", fake);
                    session.Parameters.Register("/unset", 7, "number", true);
                    fake.SimulateConnect(1);
                    fake.SimulateText(1,
                        "{\"op\":\"setParameters\",\"parameters\":[{\"name\":\"/unset\",\"value\":null}],\"id\":\"unset\"}");

                    var response = JObject.Parse(fake.SentTexts(1).Last());
                    Assert.Equal("unset", response["id"]?.ToString());
                    var removed = Assert.IsType<JObject>(Assert.Single((JArray)response["parameters"]));
                    Assert.Equal("/unset", removed["name"]?.ToString());
                    Assert.False(removed.ContainsKey("value"));
                    Assert.Null(session.Parameters.GetWireParameter("/unset"));

                    fake.SentTexts(1).Clear();
                    fake.SimulateText(1,
                        "{\"op\":\"setParameters\",\"parameters\":[{\"name\":\"/unset\",\"value\":null}],\"id\":\"unset-again\"}");

                    var repeatedResponse = JObject.Parse(fake.SentTexts(1).Last());
                    Assert.Equal("unset-again", repeatedResponse["id"]?.ToString());
                    var repeated = Assert.IsType<JObject>(Assert.Single((JArray)repeatedResponse["parameters"]));
                    Assert.Equal("/unset", repeated["name"]?.ToString());
                    Assert.False(repeated.ContainsKey("value"));
                }

        [Fact]
                public void SetParametersNullBroadcastsNameOnlyRemovalToSubscribers()
                {
                    var fake = new FakeTransport();
                    var session = new FoxgloveSession("Test", fake);
                    session.Parameters.Register("/unset", 7, "number", true);
                    fake.SimulateConnect(1);
                    fake.SimulateConnect(2);
                    fake.SimulateText(2,
                        "{\"op\":\"subscribeParameterUpdates\",\"parameterNames\":[\"/unset\"]}");
                    fake.SentTexts(1).Clear();
                    fake.SentTexts(2).Clear();

                    fake.SimulateText(1,
                        "{\"op\":\"setParameters\",\"parameters\":[{\"name\":\"/unset\",\"value\":null}],\"id\":\"unset\"}");

                    var response = JObject.Parse(fake.SentTexts(1).Last());
                    var responseParameter = Assert.IsType<JObject>(Assert.Single((JArray)response["parameters"]));
                    Assert.Equal("/unset", responseParameter["name"]?.ToString());
                    Assert.False(responseParameter.ContainsKey("value"));

                    var broadcast = JObject.Parse(fake.SentTexts(2).Last());
                    var broadcastParameter = Assert.IsType<JObject>(Assert.Single((JArray)broadcast["parameters"]));
                    Assert.Equal("/unset", broadcastParameter["name"]?.ToString());
                    Assert.False(broadcastParameter.ContainsKey("value"));
                }

        [Fact]
                public void SetParametersDeduplicatesNamesWhileApplyingSequentialUpdates()
                {
                    var fake = new FakeTransport();
                    var session = new FoxgloveSession("Test", fake);
                    session.Parameters.Register("/duplicate", 1, "number", true);
                    fake.SimulateConnect(1);
                    fake.SimulateConnect(2);
                    fake.SimulateText(2,
                        "{\"op\":\"subscribeParameterUpdates\",\"parameterNames\":[\"/duplicate\"]}");
                    fake.SentTexts(1).Clear();
                    fake.SentTexts(2).Clear();

                    fake.SimulateText(1,
                        "{\"op\":\"setParameters\",\"parameters\":[" +
                        "{\"name\":\"/duplicate\",\"value\":2}," +
                        "{\"name\":\"/duplicate\",\"value\":3}],\"id\":\"duplicate\"}");

                    var response = JObject.Parse(fake.SentTexts(1).Last());
                    var responseParameters = Assert.IsType<JArray>(response["parameters"]);
                    var responseParameter = Assert.Single(responseParameters);
                    Assert.Equal(3, responseParameter["value"]?.Value<int>());

                    var broadcast = JObject.Parse(fake.SentTexts(2).Last());
                    var broadcastParameters = Assert.IsType<JArray>(broadcast["parameters"]);
                    var broadcastParameter = Assert.Single(broadcastParameters);
                    Assert.Equal(3, broadcastParameter["value"]?.Value<int>());
                }

        [Fact]
                public void RuntimeTrySetParameterNullDoesNotUnsetWritableEntry()
                {
                    using var runtime = new FoxgloveRuntime(
                        new FakeTransport(),
                        new SystemClock(),
                        new DefaultSchemaRegistry());
                    runtime.RegisterParameter("/runtime-unset", 7, "number", true);

                    Assert.False(runtime.TrySetParameter("/runtime-unset", null));
                    Assert.Equal(7, runtime.Parameters.GetWireParameter("/runtime-unset").Value.Value<int>());
                    Assert.False(runtime.TrySetParameter("/runtime-unset", JValue.CreateNull()));
                    Assert.Equal(7, runtime.Parameters.GetWireParameter("/runtime-unset").Value.Value<int>());
                }

        private static void AssertEqual<T>(T expected, T actual, string label) where T : IEquatable<T>
                {
                    Assert.True(expected.Equals(actual), $"{label} (expected={expected}, actual={actual})");
                }

        private static byte[] EncodeClientServiceCallRequest(
                    uint serviceId,
                    uint callId,
                    string encoding,
                    byte[] payload)
                {
                    var encodingBytes = Encoding.UTF8.GetBytes(encoding ?? "");
                    payload ??= Array.Empty<byte>();
                    var frame = new byte[1 + 4 + 4 + 4 + encodingBytes.Length + payload.Length];
                    frame[0] = ClientOpcode.ServiceCallRequest;
                    BinaryEncoding.WriteU32LE(frame, 1, serviceId);
                    BinaryEncoding.WriteU32LE(frame, 5, callId);
                    BinaryEncoding.WriteU32LE(frame, 9, (uint)encodingBytes.Length);
                    Buffer.BlockCopy(encodingBytes, 0, frame, 13, encodingBytes.Length);
                    Buffer.BlockCopy(payload, 0, frame, 13 + encodingBytes.Length, payload.Length);
                    return frame;
                }

        private static void EnqueueCompletedCall(
                    FoxgloveSession session,
                    uint serviceId,
                    uint clientId,
                    uint callId)
                {
                    session.Services.Enqueue(serviceId, callId, clientId, "json", Encoding.UTF8.GetBytes("{}"));
                    session.Services.CompleteResponse(clientId, callId, "json", Encoding.UTF8.GetBytes("{\"ok\":true}"));
                }

        private sealed class ThrowOnceClock : IFoxgloveClock
                {
                    public bool ThrowOnNextRead { get; set; }

                    public ulong NowNs
                    {
                        get
                        {
                            if (ThrowOnNextRead)
                            {
                                ThrowOnNextRead = false;
                                throw new InvalidOperationException("Injected clock failure.");
                            }

                            return 1;
                        }
                    }
                }

        private sealed class FakeTransport : IFoxgloveTransport
                {
                    public bool IsRunning => true;
                    public event Action<uint> OnClientConnected;
                    public event Action<uint> OnClientDisconnected { add { } remove { } }
                    public event Action<uint, string> OnTextReceived;
                    public event Action<uint, byte[]> OnBinaryReceived;
                    private readonly Dictionary<uint, List<string>> _sentTexts = new();
                    private readonly Dictionary<uint, List<byte[]>> _sentBinaries = new();
                    public readonly List<string> BroadcastTexts = new();
                    public readonly List<string> OrderedTexts = new();
                    public uint? ThrowBinaryForClientId { get; set; }
                    public int ThrowBroadcastCount { get; set; }
                    public bool RecordBroadcastBeforeThrow { get; set; }
                    public int ThrowSendTextCount { get; set; }

                    public void Start(string host, int port) { }
                    public void Stop() { }
                    public void Dispose() { }
                    public void SendText(uint clientId, string json)
                    {
                        if (ThrowSendTextCount > 0)
                        {
                            ThrowSendTextCount--;
                            throw new InvalidOperationException("Injected text send failure.");
                        }
                        if (!_sentTexts.ContainsKey(clientId)) _sentTexts[clientId] = new();
                        _sentTexts[clientId].Add(json);
                        OrderedTexts.Add(json);
                    }
                    public void SendBinary(uint clientId, byte[] data)
                    {
                        if (ThrowBinaryForClientId == clientId)
                            throw new InvalidOperationException("Injected binary send failure.");
                        if (!_sentBinaries.ContainsKey(clientId)) _sentBinaries[clientId] = new();
                        _sentBinaries[clientId].Add(data);
                    }
                    public void BroadcastText(string json)
                    {
                        if (ThrowBroadcastCount > 0)
                        {
                            ThrowBroadcastCount--;
                            if (RecordBroadcastBeforeThrow)
                                BroadcastTexts.Add(json);
                            throw new InvalidOperationException("Injected broadcast failure.");
                        }
                        BroadcastTexts.Add(json);
                        OrderedTexts.Add(json);
                    }
                    public void BroadcastBinary(byte[] data) { }
                    public List<string> SentTexts(uint clientId) => _sentTexts.TryGetValue(clientId, out var l) ? l : new();
                    public List<byte[]> SentBinaries(uint clientId) => _sentBinaries.TryGetValue(clientId, out var l) ? l : new();
                    public void SimulateConnect(uint clientId) => OnClientConnected?.Invoke(clientId);
                    public void SimulateText(uint clientId, string json) => OnTextReceived?.Invoke(clientId, json);
                    public void SimulateBinary(uint clientId, byte[] data) => OnBinaryReceived?.Invoke(clientId, data);
                }

        private sealed class ConnectRaceTransport : IFoxgloveTransport
                {
                    private readonly object _gate = new();
                    private readonly HashSet<uint> _connected = new();
                    private readonly Dictionary<uint, List<string>> _sentTexts = new();
                    private int _serverInfoBlockEntered;

                    public bool IsRunning => true;
                    public event Action<uint> OnClientConnected;
                    public event Action<uint> OnClientDisconnected { add { } remove { } }
                    public event Action<uint, string> OnTextReceived;
                    public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
                    public readonly ManualResetEventSlim ServerInfoEntered = new(false);
                    public readonly ManualResetEventSlim ReleaseServerInfo = new(false);
                    public int ThrowSendTextCount { get; set; }
                    public bool RecordBeforeThrow { get; set; }

                    public void Start(string host, int port) { }
                    public void Stop() { }
                    public void Dispose() { }

                    public void SendText(uint clientId, string json)
                    {
                        if (ThrowSendTextCount > 0)
                        {
                            if (RecordBeforeThrow)
                                RecordText(clientId, json);
                            ThrowSendTextCount--;
                            throw new InvalidOperationException("Injected text send failure.");
                        }

                        RecordText(clientId, json);

                        if (clientId == 1
                            && JObject.Parse(json)["op"]?.ToString() == "serverInfo"
                            && Interlocked.Exchange(ref _serverInfoBlockEntered, 1) == 0)
                        {
                            ServerInfoEntered.Set();
                            ReleaseServerInfo.Wait();
                        }
                    }

                    private void RecordText(uint clientId, string json)
                    {
                        lock (_gate)
                        {
                            if (!_sentTexts.TryGetValue(clientId, out var messages))
                            {
                                messages = new List<string>();
                                _sentTexts[clientId] = messages;
                            }
                            messages.Add(json);
                        }
                    }

                    public void SendBinary(uint clientId, byte[] data) { }

                    public void BroadcastText(string json)
                    {
                        uint[] clients;
                        lock (_gate)
                            clients = _connected.ToArray();
                        foreach (var clientId in clients)
                            SendText(clientId, json);
                    }

                    public void BroadcastBinary(byte[] data) { }

                    public List<string> MessagesFor(uint clientId)
                    {
                        lock (_gate)
                            return _sentTexts.TryGetValue(clientId, out var messages)
                                ? new List<string>(messages)
                                : new List<string>();
                    }

                    public void ClearMessages()
                    {
                        lock (_gate)
                            _sentTexts.Clear();
                    }

                    public void SimulateConnect(uint clientId)
                    {
                        lock (_gate)
                            _connected.Add(clientId);
                        OnClientConnected?.Invoke(clientId);
                    }

                    public void SimulateText(uint clientId, string json) => OnTextReceived?.Invoke(clientId, json);
                }
    }
}
