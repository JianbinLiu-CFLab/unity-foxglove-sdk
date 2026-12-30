// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: McapDataLoader null-query and empty-filter backfill tests.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Sockets;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    [Trait("Domain", "Mcap")]
    public sealed class DataLoaderBackfillNullTests
    {
        [Fact]
                public void McapDataLoaderBackfillAcceptsNullQueryAndEmptyFiltersReturnLatest()
                {
                    using var stream = BuildIndexedTwoChannelMcap();
                    using var loader = new McapDataLoader(stream, leaveOpen: true);

                    var init = loader.Initialize();
                    Assert.Equal(2, init.Channels.Count);
                    Assert.Equal(new[] { "/alpha", "/beta" }, init.Channels.Select(c => c.Topic).OrderBy(t => t, StringComparer.Ordinal).ToArray());

                    var nullQueryBackfill = loader.GetBackfill(null);
                    Assert.Equal(2, nullQueryBackfill.Count);
                    Assert.Equal(new ulong[] { 15, 25 }, nullQueryBackfill.Select(m => m.LogTime).OrderBy(t => t).ToArray());

                    var emptyFilterBackfill = loader.GetBackfill(new McapDataLoaderBackfillQuery
                    {
                        TimeNs = 100,
                        ChannelIds = new List<ushort>(),
                        Topics = new List<string>()
                    });
                    Assert.Equal(2, emptyFilterBackfill.Count);
                    Assert.Equal(new ulong[] { 15, 25 }, emptyFilterBackfill.Select(m => m.LogTime).OrderBy(t => t).ToArray());
                }

        private static MemoryStream BuildIndexedTwoChannelMcap()
                {
                    var stream = new MemoryStream();
                    using (var writer = new McapWriter(stream, leaveOpen: true))
                    {
                        writer.WriteMagic();
                        writer.WriteHeader(string.Empty, "p3b");
                        writer.WriteChannel(1, 0, "/alpha", "json", new Dictionary<string, string>());
                        writer.WriteChannel(2, 0, "/beta", "json", new Dictionary<string, string>());
                        writer.WriteMessage(1, 1, 10, 10, Encoding.UTF8.GetBytes("{\"v\":1}"));
                        writer.WriteMessage(1, 2, 15, 15, Encoding.UTF8.GetBytes("{\"v\":2}"));
                        writer.WriteMessage(2, 1, 20, 20, Encoding.UTF8.GetBytes("{\"v\":3}"));
                        writer.WriteMessage(2, 2, 25, 25, Encoding.UTF8.GetBytes("{\"v\":4}"));
                        writer.WriteDataEnd();
                        var summary = new McapFileSummary
                        {
                            Statistics = new McapStatistics
                            {
                                MessageCount = 4,
                                ChannelCount = 2,
                                MessageStartTime = 10,
                                MessageEndTime = 25,
                                ChannelMessageCounts = new Dictionary<ushort, ulong> { [1] = 2, [2] = 2 }
                            }
                        };
                        summary.Channels.Add(new McapChannel { Id = 1, Topic = "/alpha", MessageEncoding = "json" });
                        summary.Channels.Add(new McapChannel { Id = 2, Topic = "/beta", MessageEncoding = "json" });
                        McapSummarySerializer.WriteSummaryAndFooter(writer, summary, true, true);
                        writer.WriteMagic();
                        writer.Flush();
                    }

                    stream.Position = 0;
                    return stream;
                }
    }
}
