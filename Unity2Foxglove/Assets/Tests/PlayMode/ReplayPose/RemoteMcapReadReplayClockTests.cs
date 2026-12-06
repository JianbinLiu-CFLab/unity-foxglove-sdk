using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Unity.FoxgloveSDK.IO;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.TestTools;

namespace Unity2Foxglove.Tests.PlayMode
{
    [Category("RemoteMcapReplayClock")]
    public sealed class RemoteMcapReadReplayClockTests
    {
        private ReplayPoseFixture _fixture;

        [UnityTearDown]
        public IEnumerator ReleaseRemoteMcapReplayClockFixture()
        {
            if (_fixture != null)
                yield return _fixture.StopReplayPoseScene();
            _fixture = null;
        }

        [UnityTest]
        public IEnumerator ReadingRemoteMcapRangeLeavesTheClockPausedUntilAnExplicitSeek()
        {
            _fixture = new ReplayPoseFixture();
            yield return _fixture.StartReplayPoseScene(serveRemoteMcap: true);
            Assert.That(_fixture.StartupProblem, Is.Null);
            var cursor = _fixture.Cursor;
            var initial = cursor.State;
            Assert.That(initial.time.IsAt(_fixture.Reference.startNs), Is.True);
            var scope = initial.sceneProgress.scope;

            using var manifest = RemoteMcapReplayClockGet("/v1/manifest");
            yield return manifest.SendWebRequest();
            Assert.That(manifest.responseCode, Is.EqualTo(200), manifest.error);
            var sources = JsonUtility.FromJson<RemoteMcapReplayClockManifest>(manifest.downloadHandler.text)?.sources;
            Assert.That(sources, Has.Length.EqualTo(1));
            var manifestUrl = new Uri(_fixture.RemoteMcapBaseUri, sources[0].url);
            Assert.That(manifestUrl.AbsolutePath, Is.EqualTo("/v1/data"));
            var recording = manifestUrl.Query.TrimStart('?').Split('&')
                .Single(parameter => parameter.StartsWith("recordingId=", StringComparison.Ordinal));

            var exact = _fixture.Reference.Row("exact");
            var instant = DateTimeOffset.FromUnixTimeSeconds(exact.requestedNs / 1_000_000_000)
                .ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
            var fraction = (exact.requestedNs % 1_000_000_000).ToString("D9", CultureInfo.InvariantCulture);
            var endpointTime = Uri.EscapeDataString($"{instant}.{fraction}Z");
            using var data = RemoteMcapReplayClockGet($"/v1/data?{recording}&startTime={endpointTime}&endTime={endpointTime}");
            yield return data.SendWebRequest();
            Assert.That(data.responseCode, Is.EqualTo(200), data.error);
            using var bytes = new MemoryStream(data.downloadHandler.data, writable: false);
            using var loader = new McapDataLoader(bytes);
            Assert.That(loader.CreateIterator(new McapDataLoaderQuery { MaxMessages = 0 })
                .Any(message => message.LogTime == (ulong)exact.requestedNs
                    && message.Topic == exact.targets[0].topic), Is.True, "Expected message in the returned MCAP range.");

            for (var frame = 0; frame < 2; ++frame)
            {
                yield return null;
                yield return cursor.ReadState(Stopwatch.StartNew());
                Assert.That(cursor.State?.sceneProgress.scope, Is.EqualTo(scope), cursor.Response);
                Assert.That(cursor.State.playing, Is.False);
                Assert.That(cursor.State.time.IsAt(_fixture.Reference.startNs), Is.True, cursor.Response);
            }

            var clock = Stopwatch.StartNew();
            yield return cursor.Seek(_fixture.NextReplayPoseSequence(), exact.requestedNs, _fixture.Reference, clock);
            Assert.That(cursor.Status, Is.EqualTo(202), cursor.Response);
            do
            {
                yield return cursor.ReadState(clock);
                if (cursor.State?.time.IsAt(exact.effectiveNs) == true)
                    break;
                yield return null;
            } while (clock.Elapsed.TotalSeconds < ReplayPoseCursor.BudgetSeconds);
            Assert.That(cursor.State?.sceneProgress.scope, Is.EqualTo(scope), cursor.Response);
            Assert.That(cursor.State.playing, Is.False);
            Assert.That(cursor.State.time.IsAt(exact.effectiveNs), Is.True, cursor.Response);
        }

        private UnityWebRequest RemoteMcapReplayClockGet(string path)
        {
            var request = UnityWebRequest.Get(new Uri(_fixture.RemoteMcapBaseUri, path));
            request.timeout = 10;
            if (!string.IsNullOrEmpty(_fixture.RemoteMcapBearer))
                request.SetRequestHeader("Authorization", "Bearer " + _fixture.RemoteMcapBearer);
            return request;
        }

        [Serializable]
        private sealed class RemoteMcapReplayClockManifest
        {
            public RemoteMcapReplayClockManifestSource[] sources;
        }

        [Serializable]
        private sealed class RemoteMcapReplayClockManifestSource
        {
            public string url;
        }
    }
}
