// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class RemoteManifestGuardTests
    {
        [Fact]
        public void RemoteManifestTimestampGuardNoLongerChecksUnreachableInt64Range()
        {
            var manifest = new RemoteMcapManifest();
            manifest.Sources.Add(new RemoteMcapSource
            {
                DataUrl = "/data",
                StartTimeNs = 1_500_000_000UL,
                EndTimeNs = 1_500_000_001UL
            });
            var json = RemoteMcapOfficialManifestSerializer.Serialize(manifest);
            Assert.Contains("\"startTime\":\"1970-01-01T00:00:01.5Z\"", json, StringComparison.Ordinal);
        }
    }
}
