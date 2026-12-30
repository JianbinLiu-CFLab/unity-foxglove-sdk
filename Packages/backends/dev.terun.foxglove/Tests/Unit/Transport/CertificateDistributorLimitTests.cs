// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: Runtime behavior tests for certificate distributor concurrent client limits and WebSocket client ID exhaustion.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    public sealed class CertificateDistributorLimitTests
    {
        [Fact]
        public void CertificateDistributorRejectsConnectionsBeyondConcurrentLimit()
        {
            var certPath = Path.Combine(Path.GetTempPath(), "terun-cert-limit-" + Guid.NewGuid().ToString("N") + ".crt");
            File.WriteAllText(certPath, "CERT-DATA", Encoding.ASCII);
            var logger = new CapturingLogger();
            var registeredSlots = new List<TcpClient>();
            try
            {
                using var distributor = new FoxgloveCertificateDistributor(certPath, logger: logger, clientIoTimeoutMs: 5000);
                distributor.Start("127.0.0.1", 0);

                var listenerField = typeof(FoxgloveCertificateDistributor).GetField(
                    "_listener",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var listener = Assert.IsType<TcpListener>(listenerField.GetValue(distributor));
                var endpoint = (IPEndPoint)listener.LocalEndpoint;
                var activeField = typeof(FoxgloveCertificateDistributor).GetField(
                    "_activeClientHandlers",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var tryRegister = typeof(FoxgloveCertificateDistributor).GetMethod(
                    "TryRegisterClient",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var completeHandler = typeof(FoxgloveCertificateDistributor).GetMethod(
                    "CompleteClientHandler",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(activeField);
                Assert.NotNull(tryRegister);
                Assert.NotNull(completeHandler);

                try
                {
                    for (var i = 0; i < 10; i++)
                    {
                        var slot = new TcpClient();
                        var args = new object[] { slot, CancellationToken.None, false };
                        var accepted = Assert.IsType<bool>(tryRegister.Invoke(distributor, args));
                        Assert.True(accepted, $"Expected slot {i + 1} of 10 to register.");
                        Assert.False((bool)args[2]);
                        registeredSlots.Add(slot);
                    }

                    Assert.Equal(10, (int)activeField.GetValue(distributor));

                    using var eleventhSlot = new TcpClient();
                    var overflowArgs = new object[] { eleventhSlot, CancellationToken.None, false };
                    Assert.False(Assert.IsType<bool>(tryRegister.Invoke(distributor, overflowArgs)));
                    Assert.True((bool)overflowArgs[2]);

                    using var overflow = new TcpClient();
                    overflow.Connect(endpoint.Address, endpoint.Port);
                    Assert.True(
                        SpinWait.SpinUntil(() => logger.HasLimitWarning, 3000),
                        "Expected 11th TCP client to trigger concurrent client limit rejection warning.");
                }
                finally
                {
                    foreach (var slot in registeredSlots)
                    {
                        try { completeHandler.Invoke(distributor, new object[] { slot }); } catch { }
                        try { slot.Dispose(); } catch { }
                    }
                }

                distributor.Stop();
            }
            finally
            {
                if (File.Exists(certPath))
                    File.Delete(certPath);
            }
        }

        [Fact]
        public void ManagedWsBackendRejectsClientIdExhaustionWithoutWrappingToZero()
        {
            using var backend = new ManagedWsBackend();
            var nextField = typeof(ManagedWsBackend).GetField(
                "_nextClientId",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var allocate = typeof(ManagedWsBackend).GetMethod(
                "AllocateClientId",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(nextField);
            Assert.NotNull(allocate);

            nextField.SetValue(backend, (long)uint.MaxValue);
            var ex = Assert.Throws<TargetInvocationException>(() => allocate.Invoke(backend, null));
            var inner = Assert.IsType<InvalidOperationException>(ex.InnerException);
            Assert.Contains("exhausted", inner.Message, StringComparison.OrdinalIgnoreCase);
        }

        private sealed class CapturingLogger : IFoxgloveLogger
        {
            private int _limitWarnings;
            public bool HasLimitWarning => Volatile.Read(ref _limitWarnings) > 0;

            public void LogWarning(string message)
            {
                if (message != null && message.IndexOf("active client limit", StringComparison.OrdinalIgnoreCase) >= 0)
                    Interlocked.Increment(ref _limitWarnings);
            }

            public void LogError(string message) { }
        }
    }
}
