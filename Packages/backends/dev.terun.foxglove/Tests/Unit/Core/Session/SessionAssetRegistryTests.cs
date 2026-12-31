// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Text;
using Unity.FoxgloveSDK.Core;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Core.Session
{
    [Trait("Domain", "Session")]
    public sealed class SessionAssetRegistryTests
    {
        [Fact]
        public void AssetRegistryReadsValidFileAndRejectsOversizedTraversalAndEmptyRoot()
        {
            var root = Path.Combine(Path.GetTempPath(), "terun-asset-bounds-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                File.WriteAllText(Path.Combine(root, "ok.txt"), "asset-ok");
                File.WriteAllBytes(Path.Combine(root, "too-large.bin"), new byte[16]);

                var assets = new FoxgloveAssetRegistry();
                assets.RegisterRoot("package://bounds/", root, maxBytes: 12);

                Assert.True(assets.TryRead("package://bounds/ok.txt", out var bytes, out var error));
                Assert.Equal("asset-ok", Encoding.UTF8.GetString(bytes));
                Assert.True(string.IsNullOrEmpty(error));

                Assert.False(assets.TryRead("package://bounds/too-large.bin", out bytes, out error));
                Assert.Null(bytes);
                Assert.Contains("size limit", error, StringComparison.OrdinalIgnoreCase);

                Assert.False(assets.TryRead("package://bounds/../outside.txt", out bytes, out error));
                Assert.Null(bytes);
                Assert.Contains("Path traversal", error, StringComparison.OrdinalIgnoreCase);

                Assert.Throws<ArgumentException>(() => assets.RegisterRoot("package://bad/", "   "));
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        }
    }
}
