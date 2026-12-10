// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using System.Text;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Mcap
{
    /// <summary>Exercises the local remote MCAP prototype against indexed and summary-less files.</summary>
    [Trait("Domain", "Mcap")]
    public sealed class RemoteMcapPrototypeContractTests
    {
        private const string Token = "remote-reader-test-token";
        private const string SourceId = "remote-reader-source";
        private const string ManifestName = "Remote reader fixture";

        [Fact]
        public void RemoteMcapTypesResolveByTheirOriginalNames()
        {
            var assembly = typeof(RemoteMcapDataSourcePrototype).Assembly;
            foreach (var name in new[]
            {
                "RemoteMcapManifest",
                "RemoteMcapSource",
                "RemoteMcapTopic",
                "RemoteMcapSchema",
                "RemoteMcapProblem",
                "RemoteMcapRequest",
                "RemoteMcapAuthorizationResult",
                "RemoteMcapManifestResponse",
                "RemoteMcapDataResponse",
                "RemoteMcapManifestMapper",
                "RemoteMcapDataSourcePrototype"
            })
            {
                Assert.NotNull(assembly.GetType("Unity.FoxgloveSDK.IO." + name));
            }
        }

        [Fact]
        public void InvalidBearerDeniesManifestWithoutDataRoutes()
        {
            WithRemotePrototypeFixture(BuildRemoteIndexedReadFixture(), path =>
            {
                var prototype = new RemoteMcapDataSourcePrototype(path, SourceId, ManifestName, Token);
                var response = prototype.GetManifest(new RemoteMcapRequest { BearerToken = "wrong" });

                Assert.Equal(RemoteMcapResponseStatus.Unauthorized, response.Status);
                Assert.False(response.Authorization.Allowed);
                Assert.Contains("Bearer token rejected", response.Authorization.Reason);
                Assert.Empty(response.Manifest.Sources);
            });
        }

        [Fact]
        public void AuthorizedMultiSourceManifestReportsUnsupportedCapability()
        {
            WithRemotePrototypeFixture(BuildRemoteIndexedReadFixture(), path =>
            {
                var prototype = new RemoteMcapDataSourcePrototype(path, SourceId, ManifestName, Token);
                var request = RequestRemoteRead();
                request.RequestMultipleSources = true;

                var response = prototype.GetManifest(request);

                Assert.Equal(RemoteMcapResponseStatus.Unsupported, response.Status);
                Assert.Contains(response.Problems, problem => problem.Code == "UnsupportedMultiSource");
            });
        }

        [Fact]
        public void InMemoryResponseEnforcesExactByteCap()
        {
            var bytes = BuildRemoteIndexedReadFixture();
            WithRemotePrototypeFixture(bytes, path =>
            {
                var atLimit = new RemoteMcapDataSourcePrototype(
                    path, SourceId, ManifestName, Token, maxInMemoryDataBytes: bytes.LongLength);
                var belowLimit = new RemoteMcapDataSourcePrototype(
                    path, SourceId, ManifestName, Token, maxInMemoryDataBytes: bytes.LongLength - 1);
                var source = Assert.Single(atLimit.GetManifest(RequestRemoteRead()).Manifest.Sources);

                var allowed = atLimit.GetData(RequestRemoteRead(source.Id));
                var denied = belowLimit.GetData(RequestRemoteRead(source.Id));

                Assert.Equal(RemoteMcapResponseStatus.Ok, allowed.Status);
                Assert.Equal(bytes, allowed.Data);
                Assert.Equal(RemoteMcapResponseStatus.Unsupported, denied.Status);
                Assert.Contains(denied.Problems, problem => problem.Code == "DataTooLargeForInMemoryResponse");
                Assert.Empty(denied.Data);
            });
        }

        [Fact]
        public void IndexedManifestPreservesSourceMetadataAndProblems()
        {
            WithRemotePrototypeFixture(BuildRemoteIndexedReadFixture(), path =>
            {
                var prototype = new RemoteMcapDataSourcePrototype(path, SourceId, ManifestName, Token);

                var response = prototype.GetManifest(RequestRemoteRead());

                Assert.Equal(RemoteMcapResponseStatus.Ok, response.Status);
                Assert.True(response.Authorization.Allowed);
                Assert.Equal(ManifestName, response.Manifest.Name);
                var source = Assert.Single(response.Manifest.Sources);
                Assert.StartsWith(SourceId + "@", source.Id);
                Assert.Contains(Uri.EscapeDataString(source.Id), source.DataUrl);
                Assert.True(source.HasTimeRange);
                Assert.Equal(10UL, source.StartTimeNs);
                Assert.Equal(40UL, source.EndTimeNs);
                Assert.Equal(new[] { "/remote/a", "/remote/b" }, source.Topics.Select(topic => topic.Name));
                Assert.Equal(new ushort[] { 1, 2 }, source.Schemas.Select(schema => schema.Id));
                Assert.Contains(source.Problems, problem => problem.Code == "FoxRunSchemaMetadataMissing");
            });
        }

        [Fact]
        public void SummarylessManifestPreservesTopicsSchemaAndTimeRange()
        {
            WithRemotePrototypeFixture(BuildRemoteDirectReadFixture(), path =>
            {
                var prototype = new RemoteMcapDataSourcePrototype(path, SourceId, ManifestName, Token);

                var response = prototype.GetManifest(RequestRemoteRead());

                Assert.Equal(RemoteMcapResponseStatus.Ok, response.Status);
                var source = Assert.Single(response.Manifest.Sources);
                Assert.Equal(new[] { "/remote/direct/a", "/remote/direct/b" }, source.Topics.Select(topic => topic.Name));
                Assert.Equal("remote.Direct", Assert.Single(source.Schemas).Name);
                Assert.True(source.HasTimeRange);
                Assert.Equal(10UL, source.StartTimeNs);
                Assert.Equal(40UL, source.EndTimeNs);
            });
        }

        [Fact]
        public void UnknownSourceReturnsNotFoundProblem()
        {
            WithRemotePrototypeFixture(BuildRemoteIndexedReadFixture(), path =>
            {
                var prototype = new RemoteMcapDataSourcePrototype(path, SourceId, ManifestName, Token);

                var response = prototype.GetData(RequestRemoteRead("missing"));

                Assert.Equal(RemoteMcapResponseStatus.NotFound, response.Status);
                Assert.Contains(response.Problems, problem => problem.Code == "SourceNotFound");
            });
        }

        [Fact]
        public void AuthorizedDataBytesRoundTripThroughLocalReaders()
        {
            var bytes = BuildRemoteIndexedReadFixture();
            WithRemotePrototypeFixture(bytes, path =>
            {
                var prototype = new RemoteMcapDataSourcePrototype(path, SourceId, ManifestName, Token);
                var source = Assert.Single(prototype.GetManifest(RequestRemoteRead()).Manifest.Sources);

                var response = prototype.GetData(RequestRemoteRead(source.Id));

                Assert.Equal(RemoteMcapResponseStatus.Ok, response.Status);
                Assert.Equal(bytes, response.Data);
                using (var stream = new MemoryStream(response.Data))
                    Assert.Equal(2, new McapReader(stream).ReadSummary().Channels.Count);

                using (var reader = new McapIndexedReader(new MemoryStream(response.Data), leaveOpen: false))
                    Assert.Equal(4, reader.ReadMessages().Count);

                using var loader = new McapDataLoader(new MemoryStream(response.Data), leaveOpen: false);
                Assert.Equal(2, loader.Initialize().Channels.Count);
                Assert.Equal(4, loader.CreateIterator(new McapDataLoaderQuery()).Count());
            });
        }

        private static RemoteMcapRequest RequestRemoteRead(string sourceId = SourceId)
            => new RemoteMcapRequest { BearerToken = "Bearer " + Token, SourceId = sourceId };

        private static void WithRemotePrototypeFixture(byte[] bytes, Action<string> verify)
        {
            var path = Path.Combine(Path.GetTempPath(), "phase219-remote-read-" + Guid.NewGuid().ToString("N") + ".mcap");
            try
            {
                File.WriteAllBytes(path, bytes);
                verify(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static byte[] BuildRemoteIndexedReadFixture()
        {
            using var stream = new MemoryStream();
            using (var recorder = new McapRecorder(stream, leaveOpen: true))
            {
                recorder.AddChannel(2, "/remote/b", "json", "remote.B", "jsonschema", "{\"type\":\"object\"}");
                recorder.AddChannel(1, "/remote/a", "json", "remote.A", "jsonschema", "{\"type\":\"object\"}");
                recorder.WriteMessage(1, 10, Encoding.UTF8.GetBytes("{\"a\":10}"));
                recorder.WriteMessage(2, 20, Encoding.UTF8.GetBytes("{\"b\":20}"));
                recorder.WriteMessage(1, 30, Encoding.UTF8.GetBytes("{\"a\":30}"));
                recorder.WriteMessage(2, 40, Encoding.UTF8.GetBytes("{\"b\":40}"));
            }

            return stream.ToArray();
        }

        private static byte[] BuildRemoteDirectReadFixture()
        {
            using var stream = new MemoryStream();
            using var writer = new McapWriter(stream, leaveOpen: true);
            writer.WriteMagic();
            writer.WriteHeader("", "phase219-remote-direct");
            writer.WriteSchema(1, "remote.Direct", "jsonschema", Encoding.UTF8.GetBytes("{}"));
            writer.WriteChannel(2, 1, "/remote/direct/b", "json", null);
            writer.WriteChannel(1, 1, "/remote/direct/a", "json", null);
            writer.WriteMessage(1, 1, 10, 10, Encoding.UTF8.GetBytes("{\"a\":10}"));
            writer.WriteMessage(2, 1, 20, 20, Encoding.UTF8.GetBytes("{\"b\":20}"));
            writer.WriteMessage(1, 2, 30, 30, Encoding.UTF8.GetBytes("{\"a\":30}"));
            writer.WriteMessage(2, 2, 40, 40, Encoding.UTF8.GetBytes("{\"b\":40}"));
            writer.WriteFooter(0, 0, 0);
            writer.WriteMagic();
            return stream.ToArray();
        }
    }
}
