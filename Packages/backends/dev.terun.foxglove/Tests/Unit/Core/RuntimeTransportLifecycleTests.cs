// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    [Trait("Domain", "Core")]
    public sealed class RuntimeTransportLifecycleTests
    {
        /// <summary>
        /// A Stop followed by Start with the same transport must not throw
        /// and must produce a valid session.
        /// </summary>
        [Fact]
        public void RuntimeStopStartReusesTransport()
        {
            var transport = new LifecycleFakeTransport();
            using var runtime = new FoxgloveRuntime(transport, new SystemClock(), new DefaultSchemaRegistry());
            runtime.Start("R1", "127.0.0.1", 0);
            var sessionId = runtime.Session.SessionId;
            runtime.Stop();
            Assert.Equal(0, transport.SubscriberCount);
            Assert.Equal(0, transport.DisposeCalled);

            runtime.Start("R2", "127.0.0.1", 0);
            Assert.NotNull(runtime.Session);
            Assert.NotEqual(sessionId, runtime.Session.SessionId);
        }

        /// <summary>
        /// <c>Runtime.Dispose</c> must call <c>transport.Dispose</c>
        /// exactly once.
        /// </summary>
        [Fact]
        public void RuntimeDisposeDisposesTransport()
        {
            var transport = new LifecycleFakeTransport();
            var runtime = new FoxgloveRuntime(transport, new SystemClock(), new DefaultSchemaRegistry());
            runtime.Start("D1", "127.0.0.1", 0);
            runtime.Dispose();
            Assert.True(transport.DisposeCalled == 1, "Runtime.Dispose calls transport.Dispose exactly once");
        }

        /// <summary>
        /// After session dispose, triggering transport events (connect,
        /// text, disconnect) must not invoke disposed session handlers.
        /// </summary>
        [Fact]
        public void SessionDisposeUnbindsEvents()
        {
            var transport = new LifecycleFakeTransport();
            var session = new FoxgloveSession("S1", transport);
            Assert.True(transport.SubscriberCount > 0, "Session registers transport event handlers");
            session.Dispose();
            Assert.True(transport.SubscriberCount == 0, "Session dispose unbinds transport event handlers");

            // After dispose, triggering transport events should not invoke session handlers
            transport.SimulateConnect(1);
            transport.SimulateText(1, "{\"op\":\"subscribe\",\"subscriptions\":[{\"id\":100,\"channelId\":1}]}");
            transport.SimulateDisconnect(1);
            Assert.True(transport.SubscriberCount == 0, "Disposed session remains unbound after simulated events");
        }

        /// <summary>A failed transport Start rolls back active session state and event subscriptions so a later Start succeeds.</summary>
        [Fact]
        public void RuntimeStartRollsBackOnTransportFailureAndCanRetry()
        {
            var transport = new ThrowingStartTransport();
            using var runtime = new FoxgloveRuntime(transport, new SystemClock(), new DefaultSchemaRegistry());

            var ex = Assert.Throws<InvalidOperationException>(() => runtime.Start("rollback", "127.0.0.1", 0));
            Assert.Equal("transport start failure", ex.Message);
            Assert.True(transport.WasStarted);
            Assert.Null(runtime.Session);
            Assert.False(runtime.IsRunning);
            Assert.Equal(0, transport.HandlerBalance);

            transport.ThrowOnStart = false;
            runtime.Start("rollback-retry", "127.0.0.1", 0);
            Assert.NotNull(runtime.Session);
            Assert.True(runtime.IsRunning);
        }

        /// <summary>Repeated FoxgloveRuntime.Dispose calls dispose the underlying transport exactly once.</summary>
        [Fact]
        public void RuntimeDisposeIsIdempotentAcrossRepeatedCalls()
        {
            var transport = new LifecycleFakeTransport();
            var runtime = new FoxgloveRuntime(transport, new SystemClock(), new DefaultSchemaRegistry());

            runtime.Dispose();
            runtime.Dispose();

            Assert.Equal(1, transport.DisposeCalled);
        }

        private sealed class ThrowingStartTransport : IFoxgloveTransport
        {
            private int _handlerBalance;
            public bool ThrowOnStart = true;
            public bool WasStarted { get; private set; }
            public int HandlerBalance => _handlerBalance;
            public bool IsRunning { get; private set; }
            private event Action<uint> ClientConnected { add { } remove { } }
            private event Action<uint> ClientDisconnected { add { } remove { } }
            private event Action<uint, string> TextReceived { add { } remove { } }
            private event Action<uint, byte[]> BinaryReceived { add { } remove { } }

            public event Action<uint> OnClientConnected
            {
                add { _handlerBalance++; ClientConnected += value; }
                remove { _handlerBalance--; ClientConnected -= value; }
            }

            public event Action<uint> OnClientDisconnected
            {
                add { _handlerBalance++; ClientDisconnected += value; }
                remove { _handlerBalance--; ClientDisconnected -= value; }
            }

            public event Action<uint, string> OnTextReceived
            {
                add { _handlerBalance++; TextReceived += value; }
                remove { _handlerBalance--; TextReceived -= value; }
            }

            public event Action<uint, byte[]> OnBinaryReceived
            {
                add { _handlerBalance++; BinaryReceived += value; }
                remove { _handlerBalance--; BinaryReceived -= value; }
            }

            public void Start(string host, int port)
            {
                WasStarted = true;
                if (ThrowOnStart)
                    throw new InvalidOperationException("transport start failure");
                IsRunning = true;
            }

            public void Stop() => IsRunning = false;
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
            public void SendText(uint clientId, string json) { }
            public void SendBinary(uint clientId, byte[] data) { }
            public void Dispose() => Stop();
        }

        /// <summary>
        /// Fake transport for lifecycle tests; records dispose count
        /// and exposes event simulators for connect/disconnect/text.
        /// </summary>
        private sealed class LifecycleFakeTransport : IFoxgloveTransport
        {
            public bool IsRunning => true;
            public int DisposeCalled;
            public event Action<uint> OnClientConnected;
            public event Action<uint> OnClientDisconnected;
            public event Action<uint, string> OnTextReceived;
            public event Action<uint, byte[]> OnBinaryReceived;
            public int SubscriberCount =>
                (OnClientConnected?.GetInvocationList().Length ?? 0)
                + (OnClientDisconnected?.GetInvocationList().Length ?? 0)
                + (OnTextReceived?.GetInvocationList().Length ?? 0)
                + (OnBinaryReceived?.GetInvocationList().Length ?? 0);

            public void Start(string host, int port) { }
            public void Stop() { }
            public void Dispose() => DisposeCalled++;
            public void SendText(uint clientId, string json) { }
            public void SendBinary(uint clientId, byte[] data) { }
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
            public void SimulateConnect(uint id) => OnClientConnected?.Invoke(id);
            public void SimulateDisconnect(uint id) => OnClientDisconnected?.Invoke(id);
            public void SimulateText(uint id, string json) => OnTextReceived?.Invoke(id, json);
        }
    }
}
