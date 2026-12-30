// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.IO;
using Xunit;

namespace FoxgloveSdk.UnitTests.Mcap
{
    public sealed partial class RemoteMcapHttpServerBoundaryTests
    {
        private const string Phase222ErrorHeader = "x-foxglove-error-message";

        [Theory]
        [InlineData("GET", 200)]
        [InlineData("HEAD", 200)]
        [InlineData("GET", 206)]
        [InlineData("HEAD", 206)]
        [InlineData("GET", 416)]
        public async Task FileHttpResponseDescribesTheOpenedRecording(string method, int status)
        {
            var recording = new Phase222RecordingFixture();
            try
            {
                recording.PublishPhase222First();
                var switched = false;
                using var server = StartLoopbackServerWithRetry(recording.Phase222Options(() =>
                {
                    if (!switched)
                    {
                        recording.PublishPhase222Second();
                        switched = true;
                    }

                    return null;
                }));
                using var client = Phase222HttpClient(server);
                using var request = new HttpRequestMessage(new HttpMethod(method), server.Options.DirectFileRoute);
                if (status == 206)
                    request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(2, 8);
                if (status == 416)
                    request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(recording.FirstBytes.Length, null);

                using var response = await client.SendAsync(request);
                Assert.True(switched);
                Assert.Equal(status, (int)response.StatusCode);
                if (status is 206 or 416)
                    Assert.Equal(recording.FirstBytes.Length, response.Content.Headers.ContentRange?.Length);
                if (status == 206)
                {
                    Assert.Equal(2, response.Content.Headers.ContentRange?.From);
                    Assert.Equal(8, response.Content.Headers.ContentRange?.To);
                }

                if (status == 416)
                {
                    ReadPhase222ErrorHeader(response);
                    return;
                }

                Assert.Equal(status == 206 ? 7 : recording.FirstBytes.Length, response.Content.Headers.ContentLength);
                var body = await response.Content.ReadAsByteArrayAsync();
                Assert.Equal(method == "HEAD"
                    ? Array.Empty<byte>()
                    : status == 206 ? recording.FirstBytes[2..9] : recording.FirstBytes, body);

                using var next = await client.GetAsync(server.Options.DirectFileRoute);
                Assert.Equal(recording.SecondBytes, await next.Content.ReadAsByteArrayAsync());
            }
            finally
            {
                recording.RemovePhase222Files();
            }
        }

        [Theory]
        [InlineData("memory")]
        [InlineData("slice")]
        [InlineData("direct")]
        public void PublicDataRequiresTheOpenedRecordingToMatchTheRequestedId(string route)
        {
            var recording = new Phase222RecordingFixture();
            try
            {
                recording.PublishPhase222First();
                var publishOnRead = false;
                var source = recording.Phase222Source(() =>
                {
                    if (publishOnRead)
                        recording.PublishPhase222Second();
                    return "first";
                });
                var first = Assert.Single(source.GetManifest(new RemoteMcapRequest()).Manifest.Sources);
                var request = new RemoteMcapRequest { SourceId = first.Id };
                publishOnRead = true;
                if (route == "memory")
                {
                    var response = source.GetData(request);
                    Assert.NotEqual(RemoteMcapResponseStatus.Ok, response.Status);
                    Assert.Empty(response.Data);
                }
                else
                {
                    using var response = route == "slice" ? source.GetDataStream(request) : source.GetDirectFileStream(request);
                    Assert.NotEqual(RemoteMcapResponseStatus.Ok, response.Status);
                    Assert.Null(response.DataStream);
                }
            }
            finally
            {
                recording.RemovePhase222Files();
            }
        }

        [Theory]
        [InlineData(false, "sourceId")]
        [InlineData(false, "recordingId")]
        [InlineData(true, "sourceId")]
        [InlineData(true, "recordingId")]
        public async Task TaggedHttpDataRejectsPublicationDuringTheVersionLookup(bool direct, string idParameter)
        {
            var recording = new Phase222RecordingFixture();
            try
            {
                recording.PublishPhase222First();
                var generation = "first";
                var publishOnRead = false;
                using var server = StartLoopbackServerWithRetry(recording.Phase222Options(() =>
                {
                    var version = generation;
                    if (publishOnRead)
                    {
                        recording.PublishPhase222Second();
                        generation = "second";
                        publishOnRead = false;
                    }

                    return version;
                }));
                using var client = Phase222HttpClient(server);
                var first = await ReadPhase222HttpManifest(client);
                publishOnRead = true;
                var path = direct ? server.Options.DirectFileRoute : "/v1/data";
                var query = "?" + idParameter + "=";
                var bounds = direct ? string.Empty
                    : "&startTime=1970-01-01T00:00:00.000000002Z&endTime=1970-01-01T00:00:00.000000002Z";
                using var interrupted = await client.GetAsync(path + query + Uri.EscapeDataString(first.Value<string>("id")) + bounds);
                Assert.Equal(HttpStatusCode.ServiceUnavailable, interrupted.StatusCode);
                ReadPhase222ErrorHeader(interrupted);

                using var stale = await client.GetAsync(path + query + Uri.EscapeDataString(first.Value<string>("id")) + bounds);
                Assert.Equal(HttpStatusCode.NotFound, stale.StatusCode);
                ReadPhase222ErrorHeader(stale);

                var second = await ReadPhase222HttpManifest(client);
                Assert.NotEqual(first.Value<string>("id"), second.Value<string>("id"));
                using var current = await client.GetAsync(path + query + Uri.EscapeDataString(second.Value<string>("id")) + bounds);
                Assert.Equal(HttpStatusCode.OK, current.StatusCode);
                var body = await current.Content.ReadAsByteArrayAsync();
                if (direct)
                {
                    Assert.Equal(recording.SecondBytes, body);
                }
                else
                {
                    using var loader = new McapDataLoader(new MemoryStream(body));
                    Assert.Equal(Phase222RecordingFixture.SecondTopic, Assert.Single(loader.Initialize().Channels).Topic);
                    Assert.Equal(2UL, Assert.Single(loader.CreateLazyIterator(new McapDataLoaderQuery())).LogTime);
                }
            }
            finally
            {
                recording.RemovePhase222Files();
            }
        }

        [Fact]
        public async Task MissingRecordingReportsNotFoundToPublicAndHttpClients()
        {
            var recording = new Phase222RecordingFixture();
            try
            {
                var source = recording.Phase222Source();
                var manifest = source.GetManifest(new RemoteMcapRequest());
                using var server = StartLoopbackServerWithRetry(recording.Phase222Options());
                using var client = Phase222HttpClient(server);
                using var httpManifest = await client.GetAsync("/v1/manifest");
                using var httpData = await client.GetAsync("/v1/data?sourceId=phase222");

                Assert.Equal(RemoteMcapResponseStatus.NotFound, manifest.Status);
                var problem = Assert.Single(manifest.Problems);
                Assert.Equal("SourceFileNotFound", problem.Code);
                Assert.Equal(HttpStatusCode.NotFound, httpManifest.StatusCode);
                Assert.Equal(HttpStatusCode.NotFound, httpData.StatusCode);
                Assert.Equal(problem.Message, ReadPhase222ErrorHeader(httpManifest));
                Assert.Equal(problem.Message, ReadPhase222ErrorHeader(httpData));
            }
            finally
            {
                recording.RemovePhase222Files();
            }
        }

        [Fact]
        public async Task ManifestReportsOngoingRecordingPublicationAsTemporary()
        {
            var recording = new Phase222RecordingFixture();
            try
            {
                recording.PublishPhase222First();
                var version = 0;
                Func<string> publishAnotherRecording = () =>
                {
                    var current = version++;
                    if (version % 2 == 0)
                        recording.PublishPhase222First();
                    else
                        recording.PublishPhase222Second();
                    return current.ToString(CultureInfo.InvariantCulture);
                };

                var source = recording.Phase222Source(publishAnotherRecording);
                var manifest = source.GetManifest(new RemoteMcapRequest());
                using var server = StartLoopbackServerWithRetry(recording.Phase222Options(publishAnotherRecording));
                using var client = Phase222HttpClient(server);
                using var httpManifest = await client.GetAsync("/v1/manifest");

                Assert.NotEqual(RemoteMcapResponseStatus.Ok, manifest.Status);
                var problem = Assert.Single(manifest.Problems);
                Assert.Equal("SourceFileUnavailable", problem.Code);
                Assert.Equal(HttpStatusCode.ServiceUnavailable, httpManifest.StatusCode);
                Assert.Equal(problem.Message, ReadPhase222ErrorHeader(httpManifest));
            }
            finally
            {
                recording.RemovePhase222Files();
            }
        }

        [WindowsRecordingShareFact]
        public async Task ManifestCacheRecoversAfterSharingFailureWithTheSameRecordingStamp()
        {
            await AssertPhase222SharingFailureRecovery(false);
        }

        [WindowsRecordingShareFact]
        public async Task ManifestCacheDoesNotRetagTheOldObjectAfterPublicationAndSharingFailure()
        {
            await AssertPhase222SharingFailureRecovery(true);
        }

        [Fact]
        public void ManifestCacheKeepsSuccessfulBytesAndDefendsThePublicCopy()
        {
            var recording = new Phase222RecordingFixture();
            try
            {
                recording.PublishPhase222First();
                var source = recording.Phase222Source();
                var request = new RemoteMcapRequest();
                var bytes = source.GetManifestBytes(request, out var error);
                Assert.Null(error);
                var manifest = source.GetManifest(request).Manifest;
                Assert.Equal(RemoteMcapOfficialManifestSerializer.Serialize(manifest), Encoding.UTF8.GetString(bytes));
                Assert.Single(Assert.Single(manifest.Sources).Topics).Name = "caller copy";
                Assert.Equal(Phase222RecordingFixture.FirstTopic,
                    Assert.Single(Assert.Single(source.GetManifest(request).Manifest.Sources).Topics).Name);
                Assert.Same(bytes, source.GetManifestBytes(request, out _));
            }
            finally
            {
                recording.RemovePhase222Files();
            }
        }

        [Fact]
        public async Task BufferedAndTimeCutRequestsHonorTheConfiguredLimit()
        {
            var recording = new Phase222RecordingFixture();
            try
            {
                recording.PublishPhase222First();
                var options = recording.Phase222Options();
                options.MaxInMemoryDataBytes = 24;
                using var server = StartLoopbackServerWithRetry(options);
                using var client = Phase222HttpClient(server);
                var manifest = await ReadPhase222HttpManifest(client);
                var sourceId = manifest.Value<string>("id");
                var source = new RemoteMcapDataSourcePrototype(recording.Path, options.SourceId, options.ManifestName,
                    string.Empty, maxInMemoryDataBytes: options.MaxInMemoryDataBytes);
                var buffered = source.GetData(new RemoteMcapRequest { SourceId = sourceId });
                Assert.Equal(RemoteMcapResponseStatus.Unsupported, buffered.Status);
                Assert.Equal("DataTooLargeForInMemoryResponse", Assert.Single(buffered.Problems).Code);

                using var slice = await client.GetAsync(manifest.Value<string>("url"));
                Assert.Equal(HttpStatusCode.BadRequest, slice.StatusCode);
                ReadPhase222ErrorHeader(slice);

                using var direct = await client.GetAsync(options.DirectFileRoute);
                Assert.Equal(HttpStatusCode.OK, direct.StatusCode);
                Assert.Equal(recording.FirstBytes, await direct.Content.ReadAsByteArrayAsync());
            }
            finally
            {
                recording.RemovePhase222Files();
            }
        }

        private static async Task AssertPhase222SharingFailureRecovery(bool primePreviousRecording)
        {
            var recording = new Phase222RecordingFixture();
            try
            {
                recording.PublishPhase222First();
                var generation = "first";
                var source = recording.Phase222Source(() => generation);
                using var server = StartLoopbackServerWithRetry(recording.Phase222Options(() => generation));
                using var client = Phase222HttpClient(server);
                var request = new RemoteMcapRequest();
                if (primePreviousRecording)
                {
                    var first = Assert.Single(source.GetManifest(request).Manifest.Sources);
                    Assert.Equal(Phase222RecordingFixture.FirstTopic, Assert.Single(first.Topics).Name);
                    source.GetManifestBytes(request, out _);
                    Assert.Equal(first.Id, (await ReadPhase222HttpManifest(client)).Value<string>("id"));
                }

                recording.PublishPhase222Second();
                generation = "second";
                var timestamp = File.GetLastWriteTimeUtc(recording.Path);
                RemoteMcapManifestResponse publicFailure;
                RemoteMcapManifestResponse bytesFailure;
                HttpResponseMessage httpFailure;
                HttpResponseMessage streamFailure;
                using (new FileStream(recording.Path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                {
                    source.GetManifestBytes(request, out bytesFailure);
                    publicFailure = source.GetManifest(request);
                    httpFailure = await client.GetAsync("/v1/manifest");
                    streamFailure = await client.GetAsync("/v1/data?recordingId=phase222%40generation%3Asecond");
                }

                using var failedManifest = httpFailure;
                using var failedStream = streamFailure;
                Assert.Equal(timestamp, File.GetLastWriteTimeUtc(recording.Path));
                var manifest = source.GetManifest(request);
                Assert.Equal(RemoteMcapResponseStatus.Ok, manifest.Status);
                var second = Assert.Single(manifest.Manifest.Sources);
                Assert.Equal(Phase222RecordingFixture.SecondTopic, Assert.Single(second.Topics).Name);
                var bytes = source.GetManifestBytes(request, out var error);
                Assert.Null(error);
                Assert.Equal(RemoteMcapOfficialManifestSerializer.Serialize(manifest.Manifest), Encoding.UTF8.GetString(bytes));
                second.Topics[0].Name = "caller copy";
                Assert.Equal(Phase222RecordingFixture.SecondTopic,
                    Assert.Single(Assert.Single(source.GetManifest(request).Manifest.Sources).Topics).Name);
                Assert.Same(bytes, source.GetManifestBytes(request, out _));

                var httpManifest = await ReadPhase222HttpManifest(client);
                Assert.Equal(second.Id, httpManifest.Value<string>("id"));
                Assert.Equal(Phase222RecordingFixture.SecondTopic, Assert.Single((JArray)httpManifest["topics"]).Value<string>("name"));
                Assert.NotEqual(RemoteMcapResponseStatus.Ok, publicFailure.Status);
                var problem = Assert.Single(publicFailure.Problems);
                Assert.Equal("SourceFileUnavailable", problem.Code);
                Assert.NotNull(bytesFailure);
                Assert.Equal(publicFailure.Status, bytesFailure.Status);
                Assert.Equal(HttpStatusCode.ServiceUnavailable, httpFailure.StatusCode);
                Assert.Equal(HttpStatusCode.ServiceUnavailable, streamFailure.StatusCode);
                Assert.Equal(problem.Message, ReadPhase222ErrorHeader(httpFailure));
                Assert.Equal(problem.Message, ReadPhase222ErrorHeader(streamFailure));
            }
            finally
            {
                recording.RemovePhase222Files();
            }
        }

        private static HttpClient Phase222HttpClient(RemoteMcapHttpServer server)
        {
            var client = new HttpClient(new HttpClientHandler { UseProxy = false })
            {
                BaseAddress = new Uri(server.BaseUrl),
                Timeout = TimeSpan.FromSeconds(10)
            };
            client.DefaultRequestHeaders.Add("Origin", "https://replay.example");
            return client;
        }

        private static async Task<JToken> ReadPhase222HttpManifest(HttpClient client)
        {
            using var response = await client.GetAsync("/v1/manifest");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return Assert.Single(JObject.Parse(await response.Content.ReadAsStringAsync())["sources"]);
        }

        private static string ReadPhase222ErrorHeader(HttpResponseMessage response)
        {
            Assert.Equal("*", Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
            Assert.Contains(Phase222ErrorHeader,
                string.Join(",", response.Headers.GetValues("Access-Control-Expose-Headers")).Split(','),
                StringComparer.OrdinalIgnoreCase);
            var message = Assert.Single(response.Headers.GetValues(Phase222ErrorHeader));
            Assert.False(string.IsNullOrWhiteSpace(message));
            return message;
        }

        private sealed class WindowsRecordingShareFactAttribute : FactAttribute
        {
            public WindowsRecordingShareFactAttribute()
            {
                if (!OperatingSystem.IsWindows())
                    Skip = "The fixture requires Windows file sharing enforcement.";
            }
        }

        private sealed class Phase222RecordingFixture
        {
            internal const string FirstTopic = "/phase222/first";
            internal const string SecondTopic = "/phase222/second";
            private readonly string _directory;
            internal string Path { get; }
            internal byte[] FirstBytes { get; } = BuildPhase222Recording(FirstTopic, 1);
            internal byte[] SecondBytes { get; } = BuildPhase222Recording(SecondTopic, 3);

            internal Phase222RecordingFixture()
            {
                _directory = Directory.CreateTempSubdirectory("phase222-recording-").FullName;
                Path = System.IO.Path.Combine(_directory, "current.mcap");
            }

            internal RemoteMcapHttpOptions Phase222Options(Func<string> generation = null)
                => new RemoteMcapHttpOptions
                {
                    McapPath = Path,
                    SourceId = "phase222",
                    GenerationVersionProvider = generation
                };

            internal RemoteMcapDataSourcePrototype Phase222Source(Func<string> generation = null)
                => new RemoteMcapDataSourcePrototype(Path, "phase222", "Phase 222", string.Empty,
                    generationVersionProvider: generation);

            internal void PublishPhase222First() => PublishPhase222Recording(FirstBytes);

            internal void PublishPhase222Second() => PublishPhase222Recording(SecondBytes);

            private void PublishPhase222Recording(byte[] bytes)
            {
                var staged = System.IO.Path.Combine(_directory, "staged.mcap");
                var previous = System.IO.Path.Combine(_directory, "previous.mcap");
                File.WriteAllBytes(staged, bytes);
                if (File.Exists(Path))
                {
                    File.Delete(previous);
                    File.Move(Path, previous);
                }

                File.Move(staged, Path);
            }

            internal void RemovePhase222Files()
            {
                foreach (var file in Directory.GetFiles(_directory))
                    DeleteTempFileWithRetry(file);
                Directory.Delete(_directory);
            }

            private static byte[] BuildPhase222Recording(string topic, int messageCount)
            {
                using var output = new MemoryStream();
                using var recorder = new McapRecorder(output, null, new McapWriterOptions { UseChunking = false });
                recorder.AddChannelPreservingMcapId(1, 1, topic, "json", string.Empty, string.Empty, string.Empty);
                var payload = Encoding.UTF8.GetBytes("{}");
                for (uint i = 1; i <= messageCount; i++)
                    recorder.WriteMessagePreservingMcapMetadata(1, i, i, i, payload);
                recorder.Close();
                return output.ToArray();
            }
        }
    }
}
