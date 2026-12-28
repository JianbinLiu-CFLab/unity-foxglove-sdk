// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Mcap
// Purpose: Behavioral tests for decoded McapDataLoader iteration, descriptor validation,
//          failure policies, custom factory caching, and disposal semantics.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Google.Protobuf;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>Covers decoded MCAP DataLoader decoders, failure policies, caching, and raw fidelity.</summary>
    [Trait("Domain", "Mcap")]
    public sealed class McapDecodedDataLoaderTests
    {
        /// <summary>Built-in JSON, Foxglove protobuf, descriptor guards, and unknown decoders return expected payloads.</summary>
        [Fact]
        public void BuiltInDecodersHandleJsonProtobufDescriptorGuardsAndUnknownEncodings()
        {
            var path = CreateDecodedFixture();
            var guardPath = CreateDescriptorGuardFixture();
            try
            {
                Assert.Equal(McapDecodeFailurePolicy.RawWithProblem, new McapDecodeOptions().FailurePolicy);

                using var loader = new McapDataLoader(path, McapSequentialReadLimits.UnlimitedForTests);
                var json = loader.CreateDecodedIterator(new McapDataLoaderQuery { Topics = new List<string> { "/dec/json" } }).Single();
                Assert.Equal(McapDecodedPayloadKind.Json, json.Payload.Kind);
                Assert.Equal(42, (int)((JToken)json.Payload.Value)["value"]);

                var proto = loader.CreateDecodedIterator(new McapDataLoaderQuery { Topics = new List<string> { "/dec/proto" } }).Single();
                Assert.Equal(McapDecodedPayloadKind.Protobuf, proto.Payload.Kind);
                var log = Assert.IsType<Foxglove.Log>(proto.Payload.Value);
                Assert.Equal("decoded protobuf", log.Message);
                Assert.Contains("decoded protobuf", proto.Payload.Text, StringComparison.Ordinal);

                var unknown = loader.CreateDecodedIterator(new McapDataLoaderQuery { Topics = new List<string> { "/dec/unknown" } }).Single();
                Assert.Equal(McapDecodedPayloadKind.Unsupported, unknown.Payload.Kind);
                Assert.Equal("McapDecodeUnsupported", Assert.Single(unknown.Problems).Code);

                using var guardLoader = new McapDataLoader(guardPath, McapSequentialReadLimits.UnlimitedForTests);
                var missing = guardLoader.CreateDecodedIterator(new McapDataLoaderQuery { Topics = new List<string> { "/dec/proto-missing-descriptor" } }).Single();
                var mismatched = guardLoader.CreateDecodedIterator(new McapDataLoaderQuery { Topics = new List<string> { "/dec/proto-mismatched-descriptor" } }).Single();
                Assert.Equal(McapDecodedPayloadKind.Failed, missing.Payload.Kind);
                Assert.Contains("descriptor is missing", missing.Payload.Text, StringComparison.Ordinal);
                Assert.Equal(McapDecodedPayloadKind.Failed, mismatched.Payload.Kind);
                Assert.Contains("does not match the bundled snapshot", mismatched.Payload.Text, StringComparison.Ordinal);
            }
            finally
            {
                TryDelete(path);
                TryDelete(guardPath);
            }
        }

        /// <summary>Failure policies preserve malformed raw data by default and throw under Throw mode.</summary>
        [Fact]
        public void FailurePoliciesKeepRawProblemOrPropagateMalformedDecodeError()
        {
            var path = CreateDecodedFixture();
            try
            {
                using var loader = new McapDataLoader(path, McapSequentialReadLimits.UnlimitedForTests);
                var failed = loader.CreateDecodedIterator(new McapDataLoaderQuery { Topics = new List<string> { "/dec/badjson" } }).Single();
                Assert.Equal(McapDecodedPayloadKind.Failed, failed.Payload.Kind);
                Assert.Equal("McapDecodeFailed", Assert.Single(failed.Problems).Code);
                Assert.Contains("not-json", Encoding.UTF8.GetString(failed.Raw.Data), StringComparison.Ordinal);

                var ex = Assert.ThrowsAny<Exception>(() => loader.CreateDecodedIterator(
                    new McapDataLoaderQuery { Topics = new List<string> { "/dec/badjson" } },
                    new McapDecodeOptions { FailurePolicy = McapDecodeFailurePolicy.Throw }).ToList());
                Assert.True(ex is Newtonsoft.Json.JsonReaderException || ex is InvalidDataException,
                    $"Unexpected exception type: {ex.GetType().FullName}");
            }
            finally
            {
                TryDelete(path);
            }
        }

        /// <summary>Custom factories run before built-ins, reuse caches across same options, fail on disposal, and preserve raw messages.</summary>
        [Fact]
        public void CustomFactoryCachingDisposalAndRawIterationFidelityHold()
        {
            var path = CreateDecodedFixture();
            try
            {
                using (var loader = new McapDataLoader(path, McapSequentialReadLimits.UnlimitedForTests))
                {
                    var factory = new CountingFactory();
                    var firstCall = loader.CreateDecodedIterator(
                        new McapDataLoaderQuery { Topics = new List<string> { "/dec/custom" } },
                        new McapDecodeOptions { DecoderFactories = new List<IMcapMessageDecoderFactory> { factory } }).ToList();
                    Assert.Equal(2, firstCall.Count);
                    Assert.All(firstCall, m => Assert.Equal(McapDecodedPayloadKind.Raw, m.Payload.Kind));
                    Assert.Equal(1, factory.TryCreateCount);
                    Assert.Equal(2, factory.DecodeCount);

                    var sharedOptions = new McapDecodeOptions { DecoderFactories = new List<IMcapMessageDecoderFactory> { factory } };
                    _ = loader.CreateDecodedIterator(new McapDataLoaderQuery { Topics = new List<string> { "/dec/custom" } }, sharedOptions).ToList();
                    _ = loader.CreateDecodedIterator(new McapDataLoaderQuery { Topics = new List<string> { "/dec/custom" } }, sharedOptions).ToList();
                    Assert.Equal(2, factory.TryCreateCount);
                    Assert.Equal(6, factory.DecodeCount);

                    var query = new McapDataLoaderQuery { StartTimeNs = 10, EndTimeNs = 40, MaxMessages = 3 };
                    var raw = loader.CreateIterator(query).ToList();
                    var decoded = loader.CreateDecodedIterator(query).ToList();
                    Assert.Equal(raw.Count, decoded.Count);
                    for (var i = 0; i < raw.Count; i++)
                    {
                        Assert.Equal(raw[i].ChannelId, decoded[i].Raw.ChannelId);
                        Assert.Equal(raw[i].LogTime, decoded[i].Raw.LogTime);
                        Assert.Equal(raw[i].Data, decoded[i].Raw.Data);
                    }

                    Assert.True(loader.TryDecodeMessage(raw[0], null, out var single));
                    Assert.Equal(raw[0].Data, single.Raw.Data);
                }

                var disposed = new McapDataLoader(path, McapSequentialReadLimits.UnlimitedForTests);
                disposed.Dispose();
                Assert.Throws<ObjectDisposedException>(() =>
                    disposed.CreateDecodedIterator(new McapDataLoaderQuery { Topics = new List<string> { "/dec/json" } }));
            }
            finally
            {
                TryDelete(path);
            }
        }

        private static string CreateDecodedFixture()
        {
            var path = TempPath("decoded");
            using (var fs = File.Create(path))
            using (var recorder = new McapRecorder(fs, null, new McapWriterOptions { UseChunking = false, EnableDataCrcs = true }, leaveOpen: true))
            {
                recorder.AddChannel(1, "/dec/json", "json", "Dec.Json", "jsonschema", "{\"type\":\"object\"}");
                recorder.WriteMessage(1, 10, Encoding.UTF8.GetBytes("{\"value\":42}"));

                var log = new Foxglove.Log
                {
                    Level = Foxglove.Log.Types.Level.Info,
                    Message = "decoded protobuf",
                    Name = "McapDecodedDataLoaderTests"
                };
                recorder.AddChannel(2, "/dec/proto", "protobuf", "foxglove.Log", "protobuf", BundledProtobufDescriptorBase64("foxglove.Log"));
                recorder.WriteMessage(2, 20, log.ToByteArray());

                recorder.AddChannel(4, "/dec/unknown", "binary", "Dec.Binary", "binaryschema", string.Empty);
                recorder.WriteMessage(4, 40, new byte[] { 1, 2, 3 });

                recorder.AddChannel(5, "/dec/badjson", "json", "Dec.BadJson", "jsonschema", "{\"type\":\"object\"}");
                recorder.WriteMessage(5, 50, Encoding.UTF8.GetBytes("{not-json"));

                recorder.AddChannel(6, "/dec/custom", "custom", "Dec.Custom", "customschema", string.Empty);
                recorder.WriteMessage(6, 60, Encoding.UTF8.GetBytes("one"));
                recorder.WriteMessage(6, 70, Encoding.UTF8.GetBytes("two"));
                recorder.Close();
            }

            return path;
        }

        private static string CreateDescriptorGuardFixture()
        {
            var path = TempPath("descriptor");
            using (var fs = File.Create(path))
            using (var recorder = new McapRecorder(fs, null, new McapWriterOptions { UseChunking = false, EnableDataCrcs = true }, leaveOpen: true))
            {
                var log = new Foxglove.Log { Level = Foxglove.Log.Types.Level.Info, Message = "guard" };
                recorder.AddChannel(1, "/dec/proto-missing-descriptor", "protobuf", "foxglove.Log", "protobuf", string.Empty);
                recorder.WriteMessage(1, 10, log.ToByteArray());
                recorder.AddChannel(2, "/dec/proto-mismatched-descriptor", "protobuf", "foxglove.Log", "protobuf", BundledProtobufDescriptorBase64("foxglove.Color"));
                recorder.WriteMessage(2, 20, log.ToByteArray());
                recorder.Close();
            }

            return path;
        }

        private static string BundledProtobufDescriptorBase64(string schemaName)
            => Convert.ToBase64String(
                global::Foxglove.Schemas.ProtobufSchemaRegistryLoader
                    .FromDefault(new global::Unity.FoxgloveSDK.Schemas.DefaultSchemaRegistry())
                    .GetFileDescriptorSet(schemaName));

        private static string TempPath(string tag)
            => Path.Combine(Path.GetTempPath(), $"u2f-decoded-{tag}-{Guid.NewGuid():N}.mcap");

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
            }
        }

        private sealed class CountingFactory : IMcapMessageDecoderFactory
        {
            public int TryCreateCount;
            public int DecodeCount;

            public IMcapMessageDecoder TryCreate(McapSchema schema, McapChannel channel)
            {
                TryCreateCount++;
                return string.Equals(channel?.MessageEncoding, "custom", StringComparison.Ordinal)
                    ? new Decoder(this)
                    : null;
            }

            private sealed class Decoder : IMcapMessageDecoder
            {
                private readonly CountingFactory _owner;
                public Decoder(CountingFactory owner) => _owner = owner;
                public McapDecodedPayload Decode(McapDataLoaderMessage message)
                {
                    _owner.DecodeCount++;
                    return McapDecodedPayload.Raw(message.Data);
                }
            }
        }
    }
}
