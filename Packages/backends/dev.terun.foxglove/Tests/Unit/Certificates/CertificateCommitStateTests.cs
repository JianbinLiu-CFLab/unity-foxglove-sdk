// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Reflection;
using System.Text;
using Unity.FoxgloveSDK.Editor;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Certificates
{
    [Trait("Domain", "Certificates")]
    public sealed class CertificateCommitStateTests
    {
        [Fact]
        public void SuccessfulCertificateCommitReachesTerminalCleanupState()
        {
            var directory = Path.Combine(
                Path.GetTempPath(), "bd-cert-terminal-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var pfx = Path.Combine(directory, "server.pfx");
            var root = Path.Combine(directory, "root.crt");
            File.WriteAllText(pfx, "old-pfx", Encoding.ASCII);
            File.WriteAllText(root, "old-root", Encoding.ASCII);

            try
            {
                using (var transaction = FoxgloveCertificatePairTransaction.Begin(pfx, root))
                {
                    File.WriteAllText(transaction.PfxTempPath, "new-pfx", Encoding.ASCII);
                    File.WriteAllText(transaction.RootCaTempPath, "new-root", Encoding.ASCII);
                    transaction.Commit();

                    var pending = typeof(FoxgloveCertificatePairTransaction).GetMethod(
                        "HasPendingCleanup", BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(pending);
                    Assert.False((bool)pending.Invoke(transaction, null));
                }
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }
    }
}
