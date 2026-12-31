// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core
{
    [Trait("Domain", "Core")]
    public sealed class RuntimeTeardownIntegrityTests
    {
        [Fact]
        public void ClientEventsExposeAnEpochStampAndStampedFactory()
        {
            Assert.True(ClientEventGenerationGate.IsCurrent(7, 7));
            Assert.False(ClientEventGenerationGate.IsCurrent(6, 7));
        }

        [Fact]
        public void RuntimeRejectsRegistryMutationWhileRetiredSessionCleanupIsPending()
        {
            var transport = new NoopTransport();
            var runtime = new FoxgloveRuntime(
                transport,
                new SystemClock(),
                new DefaultSchemaRegistry());
            var retired = new FoxgloveSession("bd-pending", transport);
            var field = typeof(FoxgloveRuntime).GetField(
                "_sessionPendingCleanup", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);
            field.SetValue(runtime, retired);

            try
            {
                Assert.Throws<InvalidOperationException>(() => runtime.RegisterParameter(
                    "bd.pending", JValue.CreateString("value"), "string", writable: false));
                Assert.Throws<InvalidOperationException>(() => runtime.RegisterService(
                    new ServiceDescriptor { Name = "/bd/pending", Type = "bd.Pending" }));
                Assert.Throws<InvalidOperationException>(() => runtime.Parameters.Register(
                    "bd.direct", JValue.CreateString("value"), "string", writable: false));
                Assert.Throws<InvalidOperationException>(() => runtime.Assets.RegisterRoot("", ""));
                Assert.Throws<InvalidOperationException>(() => runtime.Schemas.Register(
                    new SchemaEntry { Name = "bd.Pending", Encoding = "jsonschema", Content = "{}" }));
            }
            finally
            {
                field.SetValue(runtime, null);
                retired.Dispose();
                runtime.Dispose();
            }
        }

        [Fact]
        public void StopServerTeardownHasASeparatePreCleanupRunner()
        {
            var stateType = typeof(FoxgloveRuntime).Assembly.GetType(
                "Unity.FoxgloveSDK.Components.FoxgloveManagerTeardownState");
            Assert.NotNull(stateType);
            var overload = Array.Find(
                stateType.GetMethods(BindingFlags.Static | BindingFlags.NonPublic),
                method => method.Name == "RunStopServer"
                    && method.GetParameters().Length == 9);
            Assert.NotNull(overload);
        }

        private sealed class NoopTransport : IFoxgloveTransport
        {
            public bool IsRunning => false;
            public event Action<uint> OnClientConnected { add { } remove { } }
            public event Action<uint> OnClientDisconnected { add { } remove { } }
            public event Action<uint, string> OnTextReceived { add { } remove { } }
            public event Action<uint, byte[]> OnBinaryReceived { add { } remove { } }

            public void Start(string host, int port) { }
            public void Stop() { }
            public void BroadcastText(string json) { }
            public void BroadcastBinary(byte[] data) { }
            public void SendText(uint clientId, string json) { }
            public void SendBinary(uint clientId, byte[] data) { }
            public void Dispose() { }
        }
    }
}
