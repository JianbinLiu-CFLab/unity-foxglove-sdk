// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Foxglove.Tests
// Purpose: Executes Plan 246 foxglove.mcap spec vectors against Terun.Foxglove public MCAP APIs.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Terun.Foxglove.Tests
{
    /// <summary>Verifies Plan 246 foxglove.mcap container vectors against McapStreamingReader and McapIndexedReader.</summary>
    public sealed class FoxgloveLibraryMcapSpecTests
    {
        /// <summary>Reads the official MCAP spec sample through both streaming and indexed readers and verifies all records.</summary>
        [Fact]
        public void AllFoxgloveMcapSpecVectorsPassAgainstLibraryPublicApi()
        {
            var root = LocateRepoRoot();
            var mcapVectorDir = Path.Combine(root, "spec", "vectors", "foxglove.mcap");
            var files = Directory.GetFiles(mcapVectorDir, "*.json", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.Ordinal);
            Assert.NotEmpty(files);

            var executed = 0;
            foreach (var file in files)
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                Assert.Equal("foxglove.mcap", doc.RootElement.GetProperty("capability").GetString());
                foreach (var vector in doc.RootElement.GetProperty("vectors").EnumerateArray())
                {
                    if (vector.TryGetProperty("retired", out var retired) && retired.GetBoolean())
                        continue;

                    var id = vector.GetProperty("id").GetString();
                    var input = vector.GetProperty("input");
                    var expected = vector.GetProperty("expected");
                    Assert.Equal("container-scene", input.GetProperty("kind").GetString());

                    var officialPath = Path.Combine(mcapVectorDir, input.GetProperty("officialFile").GetString().Replace('/', Path.DirectorySeparatorChar));
                    Assert.True(File.Exists(officialPath), $"{id}: missing official sample '{officialPath}'.");

                    // 1. Streaming read with CRC validation.
                    McapStreamingReadResult streamed;
                    using (var fs = File.OpenRead(officialPath))
                    using (var reader = new McapStreamingReader(fs, leaveOpen: false))
                    {
                        streamed = reader.Read(new McapReadOptions
                        {
                            Order = McapReadOrder.LogTimeAscending,
                            UseOfficialEndTimeSemantics = true,
                            ValidateCrcs = true,
                        });
                    }
                    AssertMatchesExpected(id + " (streamed)", streamed.Summary.Schemas, streamed.Summary.Channels, streamed.Messages, streamed.Metadata, streamed.Attachments, expected);

                    // 2. Indexed read with CRC validation.
                    using (var indexed = McapIndexedReader.OpenRead(officialPath))
                    {
                        var indexedMessages = indexed.ReadMessages(new McapReadOptions
                        {
                            AllowLinearFallback = false,
                            ValidateCrcs = true,
                            Order = McapReadOrder.LogTimeAscending,
                        });
                        AssertMatchesExpected(id + " (indexed)", indexed.Summary.Schemas, indexed.Summary.Channels, indexedMessages, null, null, expected);
                    }

                    executed++;
                }
            }

            Assert.True(executed > 0);
        }

        private static void AssertMatchesExpected(
            string label,
            IReadOnlyList<McapSchema> actualSchemas,
            IReadOnlyList<McapChannel> actualChannels,
            IReadOnlyList<McapMessage> actualMessages,
            IReadOnlyList<McapMetadata> actualMetadata,
            IReadOnlyList<McapAttachment> actualAttachments,
            JsonElement expected)
        {
            var schemasById = actualSchemas.ToDictionary(s => s.Id);
            var channelsById = actualChannels.ToDictionary(c => c.Id);

            // Schemas
            var expSchemas = expected.GetProperty("schemas").EnumerateArray()
                .OrderBy(s => s.GetProperty("name").GetString(), StringComparer.Ordinal)
                .ThenBy(s => s.GetProperty("encoding").GetString(), StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(expSchemas.Length, actualSchemas.Count);
            var sortedActualSchemas = actualSchemas
                .OrderBy(s => s.Name, StringComparer.Ordinal)
                .ThenBy(s => s.Encoding, StringComparer.Ordinal)
                .ToArray();
            for (var i = 0; i < expSchemas.Length; i++)
            {
                Assert.Equal(expSchemas[i].GetProperty("name").GetString(), sortedActualSchemas[i].Name);
                Assert.Equal(expSchemas[i].GetProperty("encoding").GetString(), sortedActualSchemas[i].Encoding);
                Assert.Equal(expSchemas[i].GetProperty("dataHex").GetString(), ToHex(sortedActualSchemas[i].Data));
            }

            // Channels
            var expChannels = expected.GetProperty("channels").EnumerateArray()
                .OrderBy(c => c.GetProperty("topic").GetString(), StringComparer.Ordinal)
                .ThenBy(c => c.GetProperty("messageEncoding").GetString(), StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(expChannels.Length, actualChannels.Count);
            var sortedActualChannels = actualChannels
                .OrderBy(c => c.Topic, StringComparer.Ordinal)
                .ThenBy(c => c.MessageEncoding, StringComparer.Ordinal)
                .ToArray();
            for (var i = 0; i < expChannels.Length; i++)
            {
                var exp = expChannels[i];
                var act = sortedActualChannels[i];
                Assert.Equal(exp.GetProperty("topic").GetString(), act.Topic);
                Assert.Equal(exp.GetProperty("messageEncoding").GetString(), act.MessageEncoding);
                AssertStringMapEqual(exp.GetProperty("metadata"), act.Metadata);
                if (exp.GetProperty("schema").ValueKind == JsonValueKind.Null)
                {
                    Assert.Equal((ushort)0, act.SchemaId);
                }
                else
                {
                    Assert.True(schemasById.TryGetValue(act.SchemaId, out var linkedSchema), label);
                    Assert.Equal(exp.GetProperty("schema").GetProperty("name").GetString(), linkedSchema.Name);
                }
            }

            // Messages
            var expMessages = expected.GetProperty("messages").EnumerateArray().ToArray();
            Assert.Equal(expMessages.Length, actualMessages.Count);
            for (var i = 0; i < expMessages.Length; i++)
            {
                var exp = expMessages[i];
                var act = actualMessages[i];
                var ch = channelsById[act.ChannelId];
                Assert.Equal(exp.GetProperty("topic").GetString(), ch.Topic);
                Assert.Equal(exp.GetProperty("messageEncoding").GetString(), ch.MessageEncoding);
                Assert.Equal(exp.GetProperty("sequence").GetUInt32(), act.Sequence);
                Assert.Equal(ulong.Parse(exp.GetProperty("logTimeNs").GetString(), CultureInfo.InvariantCulture), act.LogTime);
                Assert.Equal(ulong.Parse(exp.GetProperty("publishTimeNs").GetString(), CultureInfo.InvariantCulture), act.PublishTime);
                Assert.Equal(exp.GetProperty("dataHex").GetString(), ToHex(act.Data));
            }

            // Metadata and attachments (verified on streaming read)
            if (actualMetadata != null)
            {
                var expMeta = expected.GetProperty("metadata").EnumerateArray().ToArray();
                Assert.Equal(expMeta.Length, actualMetadata.Count);
                for (var i = 0; i < expMeta.Length; i++)
                {
                    Assert.Equal(expMeta[i].GetProperty("name").GetString(), actualMetadata[i].Name);
                    AssertStringMapEqual(expMeta[i].GetProperty("metadata"), actualMetadata[i].Metadata);
                }
            }

            if (actualAttachments != null)
            {
                var expAtt = expected.GetProperty("attachments").EnumerateArray().ToArray();
                Assert.Equal(expAtt.Length, actualAttachments.Count);
                for (var i = 0; i < expAtt.Length; i++)
                {
                    Assert.Equal(ulong.Parse(expAtt[i].GetProperty("logTimeNs").GetString(), CultureInfo.InvariantCulture), actualAttachments[i].LogTime);
                    Assert.Equal(ulong.Parse(expAtt[i].GetProperty("createTimeNs").GetString(), CultureInfo.InvariantCulture), actualAttachments[i].CreateTime);
                    Assert.Equal(expAtt[i].GetProperty("name").GetString(), actualAttachments[i].Name);
                    Assert.Equal(expAtt[i].GetProperty("mediaType").GetString(), actualAttachments[i].MediaType);
                    Assert.Equal(expAtt[i].GetProperty("dataHex").GetString(), ToHex(actualAttachments[i].Data));
                }
            }
        }

        private static void AssertStringMapEqual(JsonElement expectedObj, IReadOnlyDictionary<string, string> actual)
        {
            var expectedCount = 0;
            foreach (var prop in expectedObj.EnumerateObject())
            {
                expectedCount++;
                Assert.NotNull(actual);
                Assert.True(actual.TryGetValue(prop.Name, out var actualVal), $"Missing metadata key '{prop.Name}'.");
                Assert.Equal(prop.Value.GetString(), actualVal);
            }
            Assert.Equal(expectedCount, actual?.Count ?? 0);
        }

        private static string ToHex(byte[] data)
            => Convert.ToHexString(data ?? Array.Empty<byte>()).ToLowerInvariant();

        private static string LocateRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "spec"))
                    && File.Exists(Path.Combine(dir.FullName, "NuGet.config")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException($"Could not locate repository root from '{AppContext.BaseDirectory}'.");
        }
    }
}
