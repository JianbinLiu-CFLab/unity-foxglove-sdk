// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Protocol
// Purpose: Service call registry cloning, draining, encapsulation, and timeout tests.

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
    public sealed class ServiceCallRegistryTests
    {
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
    }
}
