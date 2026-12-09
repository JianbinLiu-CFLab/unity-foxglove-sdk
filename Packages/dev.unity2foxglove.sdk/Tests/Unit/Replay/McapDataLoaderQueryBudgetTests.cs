// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Replay
// Purpose: DataLoader query budgets, replay chunk CRC policy, decoder reuse and decode diagnostics.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Util;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Replay
{
    /// <summary>MCAP DataLoader and replay engine budgets, chunk handling and decode diagnostics.</summary>
    [Trait("Domain", "Replay")]
    public sealed class McapDataLoaderQueryBudgetTests
    {
        private static void WriteChunkIndex(McapWriter writer, ulong timeNs, ulong chunkOffset, ulong chunkLength, int rawLength)
        {
            writer.WriteChunkIndex(timeNs, timeNs, chunkOffset, chunkLength,
                new Dictionary<ushort, ulong>(), 0, "", (ulong)rawLength, (ulong)rawLength);
        }

        private static byte[] BuildChunkMessages(params (ushort ChannelId, uint Sequence, ulong LogTime, ulong PublishTime, string Payload)[] messages)
        {
            var chunkData = new MemoryStream();
            for (var i = 0; i < messages.Length; i++)
            {
                var message = messages[i];
                WriteInnerMessage(
                    chunkData,
                    message.ChannelId,
                    message.Sequence,
                    message.LogTime,
                    message.PublishTime,
                    Encoding.UTF8.GetBytes(message.Payload));
            }

            return chunkData.ToArray();
        }

        private static void WriteInnerMessage(Stream stream, ushort channelId, uint sequence, ulong logTime, ulong publishTime, byte[] data)
        {
            var content = new MemoryStream();
            McapWriter.WriteU16(content, channelId);
            McapWriter.WriteU32(content, sequence);
            McapWriter.WriteU64(content, logTime);
            McapWriter.WriteU64(content, publishTime);
            if (data != null && data.Length > 0)
                content.Write(data, 0, data.Length);
            WriteInnerRecord(stream, 0x05, content.ToArray());
        }

        private static void WriteInnerRecord(Stream stream, byte opcode, byte[] content)
        {
            stream.WriteByte(opcode);
            McapWriter.WriteU64(stream, (ulong)(content?.Length ?? 0));
            if (content != null && content.Length > 0)
                stream.Write(content, 0, content.Length);
        }

        private static string TempMcapPath()
            => Path.Combine(Path.GetTempPath(), "phase134_10_" + Guid.NewGuid().ToString("N") + ".mcap");

        private static void TryDelete(string path)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                File.Delete(path);
            Assert.False(!string.IsNullOrEmpty(path) && File.Exists(path),
                "134-10L-1: temporary MCAP fixture is deleted successfully: " + path);
        }

        private sealed class RecordingLogger : IFoxgloveLogger
        {
            internal readonly List<string> Warnings = new List<string>();

            public void LogWarning(string message) => Warnings.Add(message);

            public void LogError(string message)
            {
            }
        }

        private sealed class CountingDecoderFactory : IMcapMessageDecoderFactory
        {
            public int TryCreateCount;

            /// <summary>
            /// Validation method for TryCreate.
            /// </summary>
            /// <param name="schema">Schema metadata supplied to the recorder stub.</param>
            /// <param name="channel">Channel metadata supplied to the recorder stub.</param>
            /// <returns>The value produced by the validation helper.</returns>
            public IMcapMessageDecoder TryCreate(McapSchema schema, McapChannel channel)
            {
                TryCreateCount++;
                return new CountingDecoder();
            }
        }

        private sealed class NullDecoderFactory : IMcapMessageDecoderFactory
        {
            /// <summary>
            /// Validation method for TryCreate.
            /// </summary>
            /// <param name="schema">Schema metadata supplied to the recorder stub.</param>
            /// <param name="channel">Channel metadata supplied to the recorder stub.</param>
            /// <returns>The value produced by the validation helper.</returns>
            public IMcapMessageDecoder TryCreate(McapSchema schema, McapChannel channel)
                => null;
        }

        private sealed class CountingDecoder : IMcapMessageDecoder
        {
            /// <summary>
            /// Validation method for Decode.
            /// </summary>
            /// <param name="message">Diagnostic message recorded by the test double.</param>
            /// <returns>The value produced by the validation helper.</returns>
            public McapDecodedPayload Decode(McapDataLoaderMessage message)
            {
                return new McapDecodedPayload
                {
                    Kind = McapDecodedPayloadKind.Json,
                    Text = "{}",
                    RawData = message?.Data ?? Array.Empty<byte>()
                };
            }
        }

        [Fact]
        public void DefaultQueryAppliesMessageBudget()
        {
            const int extraMessages = 3;
            var totalMessages = McapDataLoaderQuery.DefaultMaxMessages + extraMessages;
            using var stream = CreateDirectFixture(totalMessages);
            using var loader = new McapDataLoader(stream, leaveOpen: true, McapSequentialReadLimits.UnlimitedForTests);

            var messages = loader.CreateIterator(new McapDataLoaderQuery()).ToList();
            Assert.True(messages.Count == McapDataLoaderQuery.DefaultMaxMessages,
                "134-10A-1: default DataLoader query applies message-count budget");
            Assert.True(messages[0].LogTime == (ulong)(extraMessages + 1),
                "134-10A-2: default DataLoader budget keeps latest chronological messages");
        }

        [Fact]
        public void ExplicitQueryCapStillWins()
        {
            using var stream = CreateDirectFixture(12);
            using var loader = new McapDataLoader(stream, leaveOpen: true, McapSequentialReadLimits.UnlimitedForTests);

            var messages = loader.CreateIterator(new McapDataLoaderQuery { MaxMessages = 2 }).ToList();
            Assert.True(messages.Count == 2,
                "134-10B-1: explicit DataLoader MaxMessages cap is honored");
            Assert.True(messages[0].LogTime == 11 && messages[1].LogTime == 12,
                "134-10B-2: explicit DataLoader cap keeps latest chronological messages");
        }

        [Fact]
        public void ExplicitUnlimitedQueryRemainsAvailable()
        {
            var totalMessages = McapDataLoaderQuery.DefaultMaxMessages + 1;
            using var stream = CreateDirectFixture(totalMessages);
            using var loader = new McapDataLoader(stream, leaveOpen: true, McapSequentialReadLimits.UnlimitedForTests);

            var messages = loader.CreateIterator(new McapDataLoaderQuery { MaxMessages = 0 }).ToList();
            Assert.True(messages.Count == totalMessages,
                "134-10C-1: explicit MaxMessages=0 remains an opt-in unlimited query");
        }

        [Fact]
        public void ReplayTickBudgetPreservesUnlimitedZero()
        {
            var engine = new McapReplayEngine { MaxMessagesPerTick = 0 };
            Assert.True(engine.MaxMessagesPerTick == 0,
                "134-10D-1: replay tick budget preserves zero as unlimited");
            engine.MaxMessagesPerTick = -10;
            Assert.True(engine.MaxMessagesPerTick == 0,
                "134-10D-2: replay tick budget treats negative values as unlimited");

            var messages = new List<McapMessage>
            {
                new McapMessage { LogTime = 1 },
                new McapMessage { LogTime = 2 }
            };
            Assert.True(McapReplayEngine.CountTickResultPrefixPreservingLogTimeGroup(messages, 0) == 2,
                "134-10D-3: replay tick cap helper treats zero as unlimited");
            Assert.True(McapReplayEngine.CountTickResultPrefixPreservingLogTimeGroup(messages, -1) == 2,
                "134-10D-4: replay tick cap helper treats negative values as unlimited");
        }

        [Fact]
        public void ReplayChunkCrcPolicyThrowsByDefault()
        {
            var path = TempMcapPath();
            try
            {
                File.WriteAllBytes(path, BuildChunkMcap(badCrc: true, reverseChunkIndexOrder: false));

                using (var engine = new McapReplayEngine())
                {
                    engine.Load(path);
                    var threw = false;
                    try { engine.Snapshot(100, new List<McapMessage>()); }
                    catch (InvalidDataException) { threw = true; }
                    Assert.True(threw,
                        "134-10E-1: replay rejects corrupt chunks by default");
                }

                using (var strict = new McapReplayEngine
                       {
                           CrcMismatchPolicy = McapReplayEngine.CorruptChunkPolicy.Skip
                       })
                {
                    strict.Load(path);
                    var result = strict.Snapshot(100, new List<McapMessage>());
                    Assert.True(result.Count == 0,
                        "134-10E-2: replay can opt into strict corrupt-chunk skip");
                }
            }
            finally
            {
                TryDelete(path);
            }
        }

        [Fact]
        public void ReplayChunkCrcPolicyEmitsWarningsAndThrows()
        {
            var path = TempMcapPath();
            try
            {
                File.WriteAllBytes(path, BuildChunkMcap(badCrc: true, reverseChunkIndexOrder: false));

                var logger = new RecordingLogger();
                using (var engine = new McapReplayEngine(logger)
                       {
                           CrcMismatchPolicy = McapReplayEngine.CorruptChunkPolicy.UseWithWarning
                       })
                {
                    engine.Load(path);
                    var result = engine.Snapshot(ulong.MaxValue, new List<McapMessage>());
                    Assert.True(result.Count == 1,
                        "134-10E-3: warning policy keeps the corrupt chunk readable");
                    Assert.True(logger.Warnings.Count == 1
                          && logger.Warnings.All(message => message.Contains(
                              "CRC mismatch; data may be corrupted.",
                              StringComparison.Ordinal)),
                        "134-10E-4: warning policy emits one diagnostic per corrupt chunk");
                }

                var strictLogger = new RecordingLogger();
                using (var strict = new McapReplayEngine(strictLogger)
                       {
                           CrcMismatchPolicy = McapReplayEngine.CorruptChunkPolicy.Throw
                       })
                {
                    strict.Load(path);
                    var threw = false;
                    try
                    {
                        strict.Snapshot(ulong.MaxValue, new List<McapMessage>());
                    }
                    catch (InvalidDataException exception)
                    {
                        threw = exception.Message.Contains(
                            "CRC mismatch; data may be corrupted.",
                            StringComparison.Ordinal);
                    }

                    Assert.True(threw,
                        "134-10E-5: throw policy raises the documented CRC mismatch exception");
                    Assert.True(strictLogger.Warnings.Count == 1,
                        "134-10E-6: throw policy records the warning before raising");
                }
            }
            finally
            {
                TryDelete(path);
            }
        }

        [Fact]
        public void ReplayChunkIndexesAreSortedOnLoad()
        {
            var path = TempMcapPath();
            try
            {
                File.WriteAllBytes(path, BuildChunkMcap(badCrc: false, reverseChunkIndexOrder: true));
                using var engine = new McapReplayEngine();
                engine.Load(path);
                Assert.True(engine.Summary.ChunkIndexes[0].MessageStartTime == 10
                      && engine.Summary.ChunkIndexes[1].MessageStartTime == 100,
                    "134-10F-1: replay sorts chunk indexes by message time on load");
            }
            finally
            {
                TryDelete(path);
            }
        }

        [Fact]
        public void TryDecodeMessageReusesDecoderRegistry()
        {
            using var stream = CreateDirectFixture(1);
            using var loader = new McapDataLoader(stream, leaveOpen: true, McapSequentialReadLimits.UnlimitedForTests);
            var raw = loader.CreateIterator(new McapDataLoaderQuery { MaxMessages = 1 }).First();
            var factory = new CountingDecoderFactory();
            var options = new McapDecodeOptions
            {
                UseBuiltInDecoders = false,
                DecoderFactories = new List<IMcapMessageDecoderFactory> { factory }
            };

            Assert.True(loader.TryDecodeMessage(raw, options, out _),
                "134-10G-1: custom decoder can decode raw DataLoader message");
            Assert.True(loader.TryDecodeMessage(raw, options, out _),
                "134-10G-2: repeated custom decode succeeds");
            Assert.True(factory.TryCreateCount == 1,
                "134-10G-3: TryDecodeMessage reuses per-loader decoder cache");

            var mutableOptions = new McapDecodeOptions
            {
                UseBuiltInDecoders = false,
                DecoderFactories = new List<IMcapMessageDecoderFactory> { new NullDecoderFactory() }
            };
            Assert.True(!loader.TryDecodeMessage(raw, mutableOptions, out _),
                "134-10G-4: unsupported mutable decoder options fail before mutation");
            var addedFactory = new CountingDecoderFactory();
            mutableOptions.DecoderFactories.Add(addedFactory);
            Assert.True(loader.TryDecodeMessage(raw, mutableOptions, out _),
                "134-10G-5: decoder cache refreshes after mutable options change");
            Assert.True(addedFactory.TryCreateCount == 1,
                "134-10G-6: refreshed decoder registry observes newly added factory");
        }

        [Fact]
        public void EmptyJsonPayloadHasExplicitDiagnostic()
        {
            using var stream = CreateDirectFixture(1, payload: Array.Empty<byte>());
            using var loader = new McapDataLoader(stream, leaveOpen: true, McapSequentialReadLimits.UnlimitedForTests);

            var decoded = loader.CreateDecodedIterator(new McapDataLoaderQuery { MaxMessages = 1 }).First();
            Assert.True(decoded.Payload.Kind == McapDecodedPayloadKind.Failed,
                "134-10H-1: empty JSON payload is surfaced as failed decode");
            Assert.True(decoded.Problems.Any(problem => problem.Message.Contains("empty", StringComparison.OrdinalIgnoreCase)),
                "134-10H-2: empty JSON payload diagnostic is explicit");
        }

        [Fact]
        public void DecodedPayloadAvailabilityDistinguishesWarnings()
        {
            var decoded = new McapDecodedMessage
            {
                Payload = new McapDecodedPayload { Kind = McapDecodedPayloadKind.Provider }
            };
            decoded.Problems.Add(new McapDecodeProblem { Severity = McapDataLoaderProblemSeverity.Warning });

            Assert.True(!decoded.IsDecoded,
                "134-10I-1: IsDecoded still requires a warning-free decode");
            Assert.True(decoded.HasDecodedPayload,
                "134-10I-2: HasDecodedPayload accepts diagnostic fallback payloads with warnings");
        }

        [Fact]
        public void RemoteManifestResponsesAreClonedAndTyped()
        {
            var path = TempMcapPath();
            try
            {
                using (var source = CreateDirectFixture(1))
                using (var destination = new FileStream(path, FileMode.Create, FileAccess.Write))
                    source.CopyTo(destination);

                var prototype = new RemoteMcapDataSourcePrototype(path, "phase134-10", "phase134-10", "token");
                var request = new RemoteMcapRequest
                {
                    BearerToken = "Bearer token",
                    SourceId = "phase134-10"
                };

                var first = prototype.GetManifest(request);
                Assert.True(first.Status == RemoteMcapResponseStatus.Ok && first.Manifest.Sources.Count == 1,
                    "134-10J-1: remote manifest authorizes with fixed-time bearer compare path");
                first.Manifest.Sources.Clear();
                var second = prototype.GetManifest(request);
                Assert.True(second.Manifest.Sources.Count == 1,
                    "134-10J-2: cached remote manifest response is returned as a defensive clone");
                Assert.True(typeof(RemoteMcapProblem).GetField(nameof(RemoteMcapProblem.Severity))?.FieldType
                      == typeof(RemoteMcapProblemSeverity),
                    "134-10J-3: remote MCAP problem severity is typed");
            }
            finally
            {
                TryDelete(path);
            }
        }

        [Fact]
        public void OptionalDecoderFactoryDiagnosticsAreExposed()
        {
            var diagnostics = McapDecodeRegistry.OptionalFactoryDiagnostics;
            Assert.True(diagnostics != null,
                "134-10K-1: optional decoder factory reflection diagnostics are exposed");
            Assert.True(diagnostics.All(message => !string.IsNullOrWhiteSpace(message)),
                "134-10K-2: optional decoder diagnostics contain no blank entries");
        }

        private static MemoryStream CreateDirectFixture(int messageCount, byte[] payload = null)
        {
            var stream = new MemoryStream();
            using (var writer = new McapWriter(stream, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader("", "phase134-10-dataloader");
                writer.WriteSchema(1, "phase134_10.Schema", "jsonschema", Encoding.UTF8.GetBytes("{}"));
                writer.WriteChannel(1, 1, "/phase134_10", "json", new Dictionary<string, string>());
                for (var i = 1; i <= messageCount; i++)
                    writer.WriteMessage(1, (uint)i, (ulong)i, (ulong)i, payload ?? Encoding.UTF8.GetBytes("{}"));
                writer.WriteFooter(0, 0, 0);
                writer.WriteMagic();
            }

            stream.Position = 0;
            return stream;
        }

        private static byte[] BuildChunkMcap(bool badCrc, bool reverseChunkIndexOrder)
        {
            var ms = new MemoryStream();
            using (var writer = new McapWriter(ms, leaveOpen: true))
            {
                writer.WriteMagic();
                writer.WriteHeader("", "phase134-10-replay");

                var firstChunkOffset = (ulong)ms.Position;
                var firstRaw = BuildChunkMessages((1, 1u, 10UL, 10UL, "{}"));
                writer.WriteChunk(10, 10, (ulong)firstRaw.Length,
                    badCrc ? 0xDEADBEEFu : Crc32Helper.Compute(firstRaw),
                    "", (ulong)firstRaw.Length, firstRaw);
                var firstChunkLength = (ulong)ms.Position - firstChunkOffset;

                var secondChunkOffset = (ulong)ms.Position;
                var secondRaw = BuildChunkMessages((1, 2u, 100UL, 100UL, "{}"));
                writer.WriteChunk(100, 100, (ulong)secondRaw.Length,
                    badCrc ? 0xDEADBEEFu : Crc32Helper.Compute(secondRaw),
                    "", (ulong)secondRaw.Length, secondRaw);
                var secondChunkLength = (ulong)ms.Position - secondChunkOffset;

                var summaryStart = (ulong)ms.Position;
                writer.WriteSchema(1, "phase134_10.Schema", "jsonschema", Encoding.UTF8.GetBytes("{}"));
                writer.WriteChannel(1, 1, "/phase134_10", "json", new Dictionary<string, string>());
                writer.WriteStatistics(2, 1, 1, 0, 0, 2, 10, 100, new Dictionary<ushort, ulong> { [1] = 2 });

                if (reverseChunkIndexOrder)
                {
                    WriteChunkIndex(writer, 100, secondChunkOffset, secondChunkLength, secondRaw.Length);
                    WriteChunkIndex(writer, 10, firstChunkOffset, firstChunkLength, firstRaw.Length);
                }
                else
                {
                    WriteChunkIndex(writer, 10, firstChunkOffset, firstChunkLength, firstRaw.Length);
                    WriteChunkIndex(writer, 100, secondChunkOffset, secondChunkLength, secondRaw.Length);
                }

                writer.WriteFooter(summaryStart, 0, 0);
                writer.WriteMagic();
                writer.Flush();
            }

            return ms.ToArray();
        }
    }
}
