// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Protocol
// Purpose: Session capabilities, logger injection, parameter preservation across restart, and DTO surface tests.

using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    [Trait("Domain", "Protocol")]
    public sealed class SessionCapabilityTests
    {
        [Fact]
                public void ServerInfoIncludesParametersSubscribe()
                {
                    var fake = new FakeTransport();
                    var s = new FoxgloveSession("Test", fake);
                    fake.SimulateConnect(1);
                    var json = fake.SentTexts[1][0];
                    Assert.True(json.Contains("parametersSubscribe"), "capabilities includes parametersSubscribe");
                    Assert.True(json.Contains("time"), "capabilities includes time");
                }

        [Fact]
                public void LoggerInjectedIntoSession()
                {
                    var testLogger = new TestLogger();
                    var transport = new FakeTransport();
                    var session = new FoxgloveSession("Test", transport, logger: testLogger);
                    session.ForceLoggerTest();
                    Assert.True(testLogger.WarningCount > 0, "Injected logger received warning messages");
                }

        [Fact]
                public void EmptyParamNamesMeansAll()
                {
                    var reg = new ParameterSubscriptionRegistry();
                    reg.Subscribe(1, new string[0]);
                    Assert.True(reg.IsSubscribed(1, "any"), "Empty subscribe → subscribed to any param");
                    reg.Unsubscribe(1, new string[0]);
                    Assert.True(!reg.IsSubscribed(1, "any"), "Empty unsubscribe → cleared all");
                }

        [Fact]
                public void StopStartPreservesParameters()
                {
                    var rt = CreateFakeTransportRuntime();
                    try
                    {
                        rt.RegisterParameter("/p1", JToken.FromObject(42), "number", true);
                        rt.RegisterService(new ServiceDescriptor
                        {
                            Name = "/svc", Type = "/svc",
                            Request = new ServiceSchemaDescriptor { SchemaName = "/r" },
                            Response = new ServiceSchemaDescriptor { SchemaName = "/s" }
                        });
                        rt.Start("Test", "127.0.0.1", 0);
                        rt.Stop();
                        rt.Start("Test", "127.0.0.1", 0);
                        var p = rt.Parameters.GetWireParameter("/p1");
                        Assert.True(p != null, "Parameter survives Stop/Start");
                        Assert.True((int)p.Value == 42, "Parameter value survives");
                        Assert.Equal("/svc", Assert.Single(rt.GetServicesSnapshot()).Name);
                    }
                    finally { rt.Dispose(); }
                }

        [Theory]
                [InlineData("Unity.FoxgloveSDK.Protocol.ServerInfo")]
                [InlineData("Unity.FoxgloveSDK.Protocol.DataTimestamp")]
                [InlineData("Unity.FoxgloveSDK.Protocol.Advertise")]
                [InlineData("Unity.FoxgloveSDK.Protocol.AdvertiseChannel")]
                [InlineData("Unity.FoxgloveSDK.Protocol.Unadvertise")]
                [InlineData("Unity.FoxgloveSDK.Protocol.StatusMessage")]
                [InlineData("Unity.FoxgloveSDK.Protocol.RemoveStatusMessage")]
                [InlineData("Unity.FoxgloveSDK.Protocol.SubscribeMessage")]
                [InlineData("Unity.FoxgloveSDK.Protocol.Subscription")]
                [InlineData("Unity.FoxgloveSDK.Protocol.UnsubscribeMessage")]
                [InlineData("Unity.FoxgloveSDK.Protocol.ParameterValues")]
                [InlineData("Unity.FoxgloveSDK.Protocol.Parameter")]
                [InlineData("Unity.FoxgloveSDK.Protocol.SetParameters")]
                [InlineData("Unity.FoxgloveSDK.Protocol.SubscribeParameterUpdates")]
                [InlineData("Unity.FoxgloveSDK.Protocol.UnsubscribeParameterUpdates")]
                [InlineData("Unity.FoxgloveSDK.Protocol.GetParameters")]
                [InlineData("Unity.FoxgloveSDK.Protocol.AdvertiseServices")]
                [InlineData("Unity.FoxgloveSDK.Protocol.UnadvertiseServices")]
                [InlineData("Unity.FoxgloveSDK.Protocol.ServiceDescriptor")]
                [InlineData("Unity.FoxgloveSDK.Protocol.ServiceSchemaDescriptor")]
                [InlineData("Unity.FoxgloveSDK.Protocol.ServiceCallFailure")]
                [InlineData("Unity.FoxgloveSDK.Protocol.SubscribeConnectionGraph")]
                [InlineData("Unity.FoxgloveSDK.Protocol.UnsubscribeConnectionGraph")]
                [InlineData("Unity.FoxgloveSDK.Protocol.ConnectionGraphUpdate")]
                [InlineData("Unity.FoxgloveSDK.Protocol.PublishedTopic")]
                [InlineData("Unity.FoxgloveSDK.Protocol.SubscribedTopic")]
                [InlineData("Unity.FoxgloveSDK.Protocol.AdvertisedService")]
                [InlineData("Unity.FoxgloveSDK.Protocol.FetchAsset")]
                [InlineData("Unity.FoxgloveSDK.Protocol.Subprotocol")]
                [InlineData("Unity.FoxgloveSDK.Protocol.Capability")]
                [InlineData("Unity.FoxgloveSDK.Protocol.FoxgloveEnumConverter")]
                [InlineData("Unity.FoxgloveSDK.Protocol.FoxgloveStatusLevel")]
                public void ProtocolDtoTypesRemainAvailable(string typeName)
                {
                    var type = typeof(ServerInfo).Assembly.GetType(typeName, throwOnError: false, ignoreCase: false);
                    Assert.NotNull(type);
                    Assert.Equal(typeName, type.FullName);
                }

        private static FoxgloveRuntime CreateFakeTransportRuntime()
                    => new FoxgloveRuntime(new FakeTransport(), new SystemClock(), new DefaultSchemaRegistry());

        private sealed class FakeTransport : IFoxgloveTransport
                {
                    public bool IsRunning => true;
                    public event Action<uint> OnClientConnected;
                    public event Action<uint> OnClientDisconnected { add { } remove { } }
                    public event Action<uint, string> OnTextReceived { add { } remove { } }
                    public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }
                    public System.Collections.Generic.Dictionary<uint, System.Collections.Generic.List<string>> SentTexts = new();
                    public void Start(string host, int port) { }
                    public void Stop() { }
                    public void Dispose() { }
                    public void SendText(uint clientId, string json)
                    {
                        if (!SentTexts.ContainsKey(clientId)) SentTexts[clientId] = new();
                        SentTexts[clientId].Add(json);
                    }
                    public void SendBinary(uint clientId, byte[] data) { }
                    public void BroadcastText(string json) { }
                    public void BroadcastBinary(byte[] data) { }
                    public void SimulateConnect(uint id) => OnClientConnected?.Invoke(id);
                }

        private class TestLogger : IFoxgloveLogger
                {
                    public int WarningCount;
                    public void LogWarning(string message) { WarningCount++; }
                    public void LogError(string message) { }
                }
    }
}
