// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Capabilities, logger injection, service registry/call encapsulation,
//          time-frame encoding, and parameter/service survival across Stop/Start.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Newtonsoft.Json.Linq;
using System.Linq;
using System.Text;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests
{
    /// <summary>
    /// Server capabilities, logger injection, service registry/call encapsulation,
    /// parameter subscription matching, and time-frame binary encoding.
    /// Ported from Phase7Validation; the runtime checks inject a fake transport.
    /// </summary>
    [Trait("Phase", "7")]
    [Trait("Domain", "Protocol")]
    public class ServiceAndCapabilityTests
    {
        [Fact]
        public void ServerInfoIncludesParametersSubscribe()
        {
            var fake = new Phase7FakeTransport();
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
            var transport = new Phase7FakeTransport();
            var session = new FoxgloveSession("Test", transport, logger: testLogger);
            session.ForceLoggerTest();
            Assert.True(testLogger.WarningCount > 0, "Injected logger received warning messages");
        }

        [Fact]
        public void RemoveClientCallsDirect()
        {
            var reg = new FoxgloveServiceRegistry();
            reg.Register(new ServiceDescriptor
            {
                Name = "/t", Type = "/t",
                Request = new ServiceSchemaDescriptor { SchemaName = "/r" },
                Response = new ServiceSchemaDescriptor { SchemaName = "/s" }
            });
            reg.Enqueue(1, 1, 1, "json", new byte[] { 1 });
            reg.Enqueue(1, 2, 2, "json", new byte[] { 1 });
            reg.RemoveClientCalls(1);
            var pending = reg.GetPendingCalls();
            Assert.True(!pending.Any(c => c.ClientId == 1), "Client 1 calls removed directly from pending");
            Assert.True(pending.Any(c => c.ClientId == 2), "Client 2 calls still pending");
        }

        [Fact]
        public void PendingCallSnapshotsProtectRegistryAuthorityAndUseMonotonicTimeouts()
        {
            var timestamp = Stopwatch.Frequency;
            var reg = new FoxgloveServiceRegistry(() => timestamp);
            reg.Register(new ServiceDescriptor { Name = "/snapshot", Type = "/snapshot" });
            reg.Enqueue(1, 7, 11, "json", new byte[] { 1 });

            var snapshot = Assert.Single(reg.GetPendingCalls());
            snapshot.ClientId = 99;
            snapshot.Payload[0] = 9;

            var copied = new System.Collections.Generic.List<FoxgloveServiceCall>();
            reg.CopyPendingCallsTo(copied);
            copied[0].CallId = 88;

            var authority = Assert.Single(reg.GetPendingCalls());
            Assert.Equal(11u, authority.ClientId);
            Assert.Equal(7u, authority.CallId);
            Assert.Equal(1, authority.Payload[0]);

            timestamp += Stopwatch.Frequency * 2;
            reg.SweepTimeouts(TimeSpan.FromSeconds(1));

            var completed = Assert.Single(reg.DrainCompleted());
            Assert.Equal(11u, completed.ClientId);
            Assert.Contains("timed out", completed.FailureMessage, StringComparison.Ordinal);
        }

        [Fact]
        public void EnqueueClonesCallerOwnedPayloadAndJson()
        {
            var reg = new FoxgloveServiceRegistry();
            var payload = new byte[] { 1 };
            var jsonPayload = new JObject { ["value"] = 1 };

            Assert.True(reg.TryEnqueue(1, 1, 1, "json", payload, jsonPayload, out var snapshot, out var error), error);

            payload[0] = 9;
            jsonPayload["value"] = 9;
            snapshot.Payload[0] = 8;
            snapshot.JsonPayload["value"] = 8;

            var pending = Assert.Single(reg.GetPendingCalls());
            Assert.Equal(1, pending.Payload[0]);
            Assert.Equal(1, pending.JsonPayload.Value<int>("value"));
        }

        [Fact]
        public void InternalEnqueueClonesIngressPayloadAndJson()
        {
            var reg = new FoxgloveServiceRegistry();
            var payload = new byte[] { 1 };
            var jsonPayload = new JObject { ["value"] = 1 };

            Assert.True(
                reg.TryEnqueueInternal(1, 1, 1, "json", payload, jsonPayload, out var error),
                error);

            payload[0] = 9;
            jsonPayload["value"] = 9;

            var pending = Assert.Single(reg.GetPendingCalls());
            Assert.Equal(1, pending.Payload[0]);
            Assert.Equal(1, pending.JsonPayload.Value<int>("value"));
        }

        [Fact]
        public void DrainCompletedToTransfersSnapshotsAndRemovesPending()
        {
            var reg = new FoxgloveServiceRegistry();
            reg.Enqueue(1, 1, 1, "json", new byte[] { 1 });
            var authoritative = new List<FoxgloveServiceCall>();
            reg.CopyPendingCallsToInternal(authoritative);
            reg.CompleteResponse(1, 1, "json", new byte[] { 2 });

            var completed = new List<FoxgloveServiceCall>();
            reg.DrainCompletedTo(completed);

            var call = Assert.Single(completed);
            Assert.True(call.IsCompleted);
            Assert.NotSame(authoritative[0], call);
            call.Payload[0] = 8;
            call.ResponsePayload[0] = 9;
            Assert.Equal(1, authoritative[0].Payload[0]);
            Assert.Equal(2, authoritative[0].ResponsePayload[0]);

            reg.DrainCompletedTo(completed);
            Assert.Empty(completed);
            Assert.True(reg.TryEnqueue(1, 1, 1, "json", new byte[] { 3 }, out _, out var error), error);
        }

        [Fact]
        public void CompleteResponseClonesCallerOwnedPayload()
        {
            var reg = new FoxgloveServiceRegistry();
            reg.Enqueue(1, 1, 1, "json", new byte[] { 1 });
            var response = new byte[] { 1 };

            reg.CompleteResponse(1, 1, "json", response);
            response[0] = 9;

            var completed = Assert.Single(reg.DrainCompleted());
            Assert.Equal(1, completed.ResponsePayload[0]);
        }

        [Fact]
        public void TryEnqueueRejectsOversizedPayloadAtRegistryBoundary()
        {
            var reg = new FoxgloveServiceRegistry();
            var payload = new byte[FoxgloveServiceRegistry.MaxPayloadBytes + 1];

            var accepted = reg.TryEnqueue(1, 1, 1, "json", payload, out var call, out var error);

            Assert.False(accepted);
            Assert.Null(call);
            Assert.Contains(FoxgloveServiceRegistry.MaxPayloadBytes.ToString(), error, StringComparison.Ordinal);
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
        public void ServiceCallCompleteFailEncapsulation()
        {
            var call = new FoxgloveServiceCall();
            call.Complete("json", new byte[] { 1, 2, 3 });
            Assert.True(call.IsCompleted, "Complete → IsCompleted");
            Assert.True(call.ResponsePayload.Length == 3, "Complete → payload set");

            var call2 = new FoxgloveServiceCall();
            call2.Fail("boom");
            Assert.True(call2.IsCompleted, "Fail → IsCompleted");
            Assert.True(call2.FailureMessage == "boom", "Fail → message set");
        }

        [Fact]
        public void TimeFrameFormat()
        {
            var frame = BinaryEncoding.EncodeTime(12345678901234567890UL);
            Assert.True(frame[0] == 2, "Time frame opcode is 2");
            Assert.True(frame.Length == 9, "Time frame is 9 bytes (opcode + 8 byte timestamp)");
            var decoded = BitConverter.ToUInt64(frame, 1);
            Assert.True(decoded == 12345678901234567890UL, "Time frame timestamp roundtrips");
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

        [Fact]
        public void HandlerDelegateSuccessAndFailure()
        {
            var rt = CreateFakeTransportRuntime();
            try
            {
                rt.Start("Test", "127.0.0.1", 0);
                var successfulCalls = 0;
                var failedCalls = 0;
                var successId = rt.RegisterService(new ServiceDescriptor
                {
                    Name = "/ok", Type = "/ok",
                    Request = new ServiceSchemaDescriptor { SchemaName = "/r" },
                    Response = new ServiceSchemaDescriptor { SchemaName = "/s" }
                }, _ =>
                {
                    successfulCalls++;
                    return JToken.Parse("{\"status\":\"ok\"}");
                });

                var failureId = rt.RegisterService(new ServiceDescriptor
                {
                    Name = "/boom", Type = "/boom",
                    Request = new ServiceSchemaDescriptor { SchemaName = "/r" },
                    Response = new ServiceSchemaDescriptor { SchemaName = "/s" }
                }, _ =>
                {
                    failedCalls++;
                    throw new InvalidOperationException("handler error");
                });

                var session = rt.Session;
                var payload = Encoding.UTF8.GetBytes("{}");
                session.Services.Enqueue(successId, 1, 1, "json", payload);
                session.DrainServiceCalls();
                Assert.Equal(1, successfulCalls);
                Assert.Empty(session.Services.GetPendingCalls());

                session.Services.Enqueue(failureId, 1, 2, "json", payload);
                session.DrainServiceCalls();
                Assert.Equal(1, failedCalls);
                Assert.Empty(session.Services.GetPendingCalls());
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
            => new FoxgloveRuntime(new Phase7FakeTransport(), new SystemClock(), new DefaultSchemaRegistry());

        private sealed class Phase7FakeTransport : IFoxgloveTransport
        {
            public bool IsRunning => true;
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;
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
