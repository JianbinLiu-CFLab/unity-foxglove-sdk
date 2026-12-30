// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace FoxgloveSdk.UnitTests.Mcap
{
    public sealed partial class RemoteMcapHttpServerBoundaryTests
    {
        [Fact]
        public void StreamRoutesHonorCurrentRecordingIdentity()
        {
            var path = Path.Combine(Path.GetTempPath(), "mcap-stream-identity-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                File.WriteAllBytes(path, BuildRemoteMcap(1));
                var source = new RemoteMcapDataSourcePrototype(path, "stream-identity", "Stream identity", string.Empty);
                var first = Assert.Single(source.GetManifest(new RemoteMcapRequest()).Manifest.Sources).Id;
                using (var direct = source.GetDirectFileStream(new RemoteMcapRequest()))
                {
                    Assert.Equal(RemoteMcapResponseStatus.Ok, direct.Status);
                    Assert.Equal(first, direct.SourceId);
                }

                File.WriteAllBytes(path, BuildRemoteMcap(2));
                File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(2));
                var second = Assert.Single(source.GetManifest(new RemoteMcapRequest()).Manifest.Sources).Id;
                Assert.NotEqual(first, second);

                using var staleStream = source.GetDataStream(new RemoteMcapRequest { SourceId = first });
                Assert.Equal(RemoteMcapResponseStatus.NotFound, staleStream.Status);
                using var currentStream = source.GetDataStream(new RemoteMcapRequest { SourceId = second });
                Assert.Equal(RemoteMcapResponseStatus.Ok, currentStream.Status);
            }
            finally
            {
                DeleteTempFileWithRetry(path);
            }
        }
    }
}
