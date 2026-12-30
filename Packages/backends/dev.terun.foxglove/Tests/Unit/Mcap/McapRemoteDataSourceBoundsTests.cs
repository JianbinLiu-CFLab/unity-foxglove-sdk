// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Remote MCAP data source stream lifetime, range IDs, and lazy decode single-pass tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class McapRemoteDataSourceBoundsTests
    {
        /// <summary>Remote data source caps, stream disposal, wrong source IDs, range channel ID preservation, and lazy decoded single-pass hold.</summary>
                [Fact]
                public void RemoteDataSourceCapsStreamLifetimeRangeIdsAndLazyDecodedSinglePassHold()
                {
                    var path = TempPath("remote");
                    try
                    {
                        using (var fs = File.Create(path))
                        using (var src = CreateDirectFixture())
                            src.CopyTo(fs);

                        var small = new RemoteMcapDataSourcePrototype(path, SourceId, "small", Token);
                        var smallSourceId = small.GetManifest(new RemoteMcapRequest { BearerToken = "Bearer " + Token }).Manifest.Sources.Single().Id;
                        var req = new RemoteMcapRequest { BearerToken = "Bearer " + Token, SourceId = smallSourceId };
                        var ok = small.GetData(req);
                        Assert.Equal(RemoteMcapResponseStatus.Ok, ok.Status);
                        Assert.Equal(new FileInfo(path).Length, ok.Data.Length);

                        var capped = new RemoteMcapDataSourcePrototype(path, SourceId, "capped", Token, maxInMemoryDataBytes: 32);
                        var cappedSourceId = capped.GetManifest(new RemoteMcapRequest { BearerToken = "Bearer " + Token }).Manifest.Sources.Single().Id;
                        var cappedReq = new RemoteMcapRequest { BearerToken = "Bearer " + Token, SourceId = cappedSourceId };
                        var cappedData = capped.GetData(cappedReq);
                        Assert.Equal(RemoteMcapResponseStatus.Unsupported, cappedData.Status);
                        Assert.Contains(cappedData.Problems, p => p.Code == "DataTooLargeForInMemoryResponse");
                        Assert.True(cappedData.Data == null || cappedData.Data.Length == 0);

                        using (var cappedStream = capped.GetDataStream(cappedReq))
                        {
                            Assert.Equal(RemoteMcapResponseStatus.Unsupported, cappedStream.Status);
                            Assert.Contains(cappedStream.Problems, p => p.Code == "DataTooLargeForInMemoryResponse");
                        }

                        using (var directStream = capped.GetDirectFileStream(cappedReq))
                        {
                            Assert.Equal(RemoteMcapResponseStatus.Ok, directStream.Status);
                            Assert.True(directStream.DataStream != null && directStream.DataStream.CanRead);
                            Assert.Equal(new FileInfo(path).Length, directStream.Length);
                        }

                        using (var wrongSource = small.GetDirectFileStream(new RemoteMcapRequest { BearerToken = "Bearer " + Token, SourceId = "other" }))
                        {
                            Assert.Equal(RemoteMcapResponseStatus.NotFound, wrongSource.Status);
                            Assert.Null(wrongSource.DataStream);
                        }

                        var owned = small.GetDataStream(req);
                        var underlying = owned.DataStream;
                        owned.Dispose();
                        Assert.True(underlying == null || !underlying.CanRead);

                        using (var slice = RemoteMcapRangeWriter.CreateSlice(path, new RemoteMcapRequest { SourceId = smallSourceId, StartTimeNs = 0, EndTimeNs = 100 }, maxInMemoryDataBytes: -1))
                        using (var reader = new McapIndexedReader(slice, leaveOpen: true))
                        {
                            Assert.Equal(new ushort[] { 1, 2 }, reader.Summary.Channels.Select(c => c.Id).OrderBy(id => id));
                            Assert.Equal(new ushort[] { 1, 2 }, reader.ReadMessages().Select(m => m.ChannelId).Distinct().OrderBy(id => id));
                        }

                        using (var loader = new McapDataLoader(path, McapSequentialReadLimits.UnlimitedForTests))
                        {
                            var lazy = loader.CreateLazyDecodedIterator(new McapDataLoaderQuery { MaxMessages = 0 });
                            var decoded = lazy.ToList();
                            Assert.Equal(4, decoded.Count);
                            Assert.All(decoded, m =>
                            {
                                Assert.Equal(McapDecodedPayloadKind.Unsupported, m.Payload.Kind);
                                Assert.Contains(m.Problems, p => p.Code == "McapDecodeUnsupported");
                            });
                            Assert.Throws<InvalidOperationException>(() => lazy.ToList());
                        }

                        var jsonPath = TempPath("remote-json");
                        try
                        {
                            using (var fs = File.Create(jsonPath))
                            using (var src = CreateJsonRangeFixture())
                                src.CopyTo(fs);

                            using (var slice = RemoteMcapRangeWriter.CreateSlice(jsonPath, new RemoteMcapRequest { SourceId = SourceId, StartTimeNs = 0, EndTimeNs = 100 }, maxInMemoryDataBytes: -1))
                            using (var reader = new McapIndexedReader(slice, leaveOpen: true))
                            {
                                var expectedIds = new ushort[] { 7, 9 };
                                Assert.Equal(expectedIds, reader.Summary.Channels.Select(c => c.Id).OrderBy(id => id));
                                Assert.Equal(expectedIds, reader.ReadMessages().Select(m => m.ChannelId).Distinct().OrderBy(id => id));
                            }

                            using (var loader = new McapDataLoader(jsonPath, McapSequentialReadLimits.UnlimitedForTests))
                            {
                                var lazy = loader.CreateLazyDecodedIterator(new McapDataLoaderQuery { MaxMessages = 0 });
                                var decoded = lazy.ToList();
                                Assert.Equal(2, decoded.Count);
                                Assert.All(decoded, m => Assert.Equal(McapDecodedPayloadKind.Json, m.Payload.Kind));
                                Assert.Throws<InvalidOperationException>(() => lazy.ToList());
                            }
                        }
                        finally { TryDelete(jsonPath); }
                    }
                    finally { TryDelete(path); }
                }

        private const string Token = "remote-token";

        private const string SourceId = "remote-source";

        private static MemoryStream CreateJsonRangeFixture()
                {
                    var ms = new MemoryStream();
                    using (var writer = new McapWriter(ms, leaveOpen: true))
                    {
                        writer.WriteMagic();
                        writer.WriteHeader("", "seq-json-range");
                        writer.WriteSchema(3, "Seq.JsonRange", "jsonschema", Encoding.UTF8.GetBytes("{}"));
                        writer.WriteChannel(9, 3, "/seq/b", "json", new Dictionary<string, string>());
                        writer.WriteChannel(7, 3, "/seq/a", "json", new Dictionary<string, string>());
                        writer.WriteMessage(7, 1, 10, 10, Encoding.UTF8.GetBytes("{\"a\":10}"));
                        writer.WriteMessage(9, 1, 20, 20, Encoding.UTF8.GetBytes("{\"b\":20}"));
                        writer.WriteFooter(0, 0, 0);
                        writer.WriteMagic();
                    }
                    ms.Position = 0;
                    return ms;
                }

        private static MemoryStream CreateDirectFixture()
                {
                    var ms = new MemoryStream();
                    using (var writer = new McapWriter(ms, leaveOpen: true))
                    {
                        writer.WriteMagic();
                        writer.WriteHeader("", "seq-direct");
                        writer.WriteSchema(1, "Seq.Schema", "jsonschema", Encoding.UTF8.GetBytes("{}"));
                        writer.WriteChannel(1, 1, "/seq/a", "binary", new Dictionary<string, string>());
                        writer.WriteChannel(2, 1, "/seq/b", "binary", new Dictionary<string, string>());
                        writer.WriteMessage(1, 1, 10, 10, Encoding.UTF8.GetBytes("payload-a10"));
                        writer.WriteMessage(2, 1, 15, 15, Encoding.UTF8.GetBytes("payload-b15"));
                        writer.WriteMessage(1, 2, 40, 40, Encoding.UTF8.GetBytes("payload-a40"));
                        writer.WriteMessage(2, 2, 50, 50, Encoding.UTF8.GetBytes("payload-b50"));
                        writer.WriteFooter(0, 0, 0);
                        writer.WriteMagic();
                    }
                    ms.Position = 0;
                    return ms;
                }

        private static string TempPath(string tag) => Path.Combine(Path.GetTempPath(), $"u2f-w4b3-{tag}-{Guid.NewGuid():N}.mcap");

        private static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }
    }
}
