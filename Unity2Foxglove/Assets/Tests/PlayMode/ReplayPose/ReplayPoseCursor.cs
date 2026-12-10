using System;
using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Unity2Foxglove.Tests.PlayMode
{
    [Serializable]
    internal struct ReplayPoseWireTime
    {
        private const long NsPerSecond = 1_000_000_000L;
        public long sec;
        public int nsec;

        internal ReplayPoseWireTime(long timeNs)
        {
            sec = timeNs / NsPerSecond;
            nsec = (int)(timeNs % NsPerSecond);
        }

        internal bool IsAt(long timeNs) => sec == timeNs / NsPerSecond && nsec == timeNs % NsPerSecond;
    }

    [Serializable]
    internal sealed class ReplayPoseCursorRecord
    {
        public string id;
        public string sequence;
        public ReplayPoseWireTime targetTime;
        public string path;
        public int messageCount;

        internal bool TryServerId(out ulong serverId) =>
            ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out serverId) && serverId != 0;

        internal bool Identifies(ulong expectedId, ulong expectedSequence, long targetNs) =>
            TryServerId(out var serverId) && serverId == expectedId && targetTime.IsAt(targetNs)
            && ulong.TryParse(sequence, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedSequence)
            && parsedSequence == expectedSequence;
    }

    [Serializable]
    internal sealed class ReplayPoseCursorIssue
    {
        public string id;
        public string code;

        internal bool Concerns(ulong serverId) =>
            ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var issueId)
            && issueId == serverId;
    }

    [Serializable]
    internal sealed class ReplayPoseCursorProgress
    {
        public string scope;
        public ReplayPoseCursorRecord latestAccepted;
        public ReplayPoseCursorRecord lastDispatched;
        public ReplayPoseCursorIssue issue;
    }

    [Serializable]
    internal sealed class ReplayPoseCursorState
    {
        public bool available;
        public bool replayEnabled;
        public bool playbackEnabled;
        public bool playing;
        public ReplayPoseWireTime time;
        public ReplayPoseWireTime startTime;
        public ReplayPoseWireTime endTime;
        public ReplayPoseCursorProgress sceneProgress;

        internal string PausedStateProblem(ReplayPoseReference reference)
        {
            if (!available || !replayEnabled || !playbackEnabled || playing)
                return "Replay is not available, enabled and paused.";
            if (!startTime.IsAt(reference.startNs) || !endTime.IsAt(reference.endNs))
                return "Replay range does not belong to the fixture.";
            return string.IsNullOrEmpty(sceneProgress?.scope) ? "Replay scope is missing." : null;
        }
    }

    internal readonly struct ReplayPoseClaim
    {
        internal readonly string Scope;
        internal readonly ulong Id;
        internal readonly ulong Sequence;
        internal readonly long TargetNs;

        private ReplayPoseClaim(string scope, ulong id, ulong sequence, long targetNs)
        {
            Scope = scope;
            Id = id;
            Sequence = sequence;
            TargetNs = targetNs;
        }

        internal static bool TryClaim(ReplayPoseCursorProgress progress, string baselineScope, ulong highWater,
            ulong sequence, long targetNs, out ReplayPoseClaim claim)
        {
            claim = default;
            var latest = progress?.latestAccepted;
            if (string.IsNullOrEmpty(baselineScope) || progress?.scope != baselineScope || latest == null
                || !latest.TryServerId(out var id) || id <= highWater || !latest.Identifies(id, sequence, targetNs))
                return false;

            claim = new ReplayPoseClaim(baselineScope, id, sequence, targetNs);
            return true;
        }

        internal string AdmissionProblem(ReplayPoseCursorProgress progress)
        {
            if (progress?.scope != Scope)
                return "Replay scope changed or was revoked.";
            if (progress.latestAccepted?.Identifies(Id, Sequence, TargetNs) != true)
                return "Measured admission was superseded or missing.";
            return progress.issue?.Concerns(Id) == true ? $"Receipt issue: {progress.issue.code}" : null;
        }

        internal string DispatchProblem(ReplayPoseCursorProgress progress, int? openingMessageCount = null)
        {
            var admissionProblem = AdmissionProblem(progress);
            if (admissionProblem != null)
                return admissionProblem;

            var dispatch = progress.lastDispatched;
            if (dispatch?.Identifies(Id, Sequence, TargetNs) != true)
                return "Matching dispatch is missing.";
            if (dispatch.path != "snapshot" || dispatch.messageCount <= 0
                || (openingMessageCount.HasValue && dispatch.messageCount != openingMessageCount.Value))
                return "Dispatch is not the same nonempty snapshot.";
            return null;
        }

        public override string ToString() => $"{Scope} / id={Id} seq={Sequence} targetNs={TargetNs}";
    }

    internal sealed class ReplayPoseCursor
    {
        internal const double BudgetSeconds = 10d;

        [Serializable]
        private sealed class SeekPayload
        {
            public string source = "foxglove-unity-cursor-bridge";
            public long sequence;
            public ReplayPoseWireTime time;
            public string mode = "seek";
            public bool didSeek = true;
            public ReplayPoseWireTime startTime;
            public ReplayPoseWireTime endTime;
        }

        private readonly HttpClient _httpClient = new(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false
        });

        private readonly Uri _endpoint;
        private readonly string _bearer;

        internal int Status { get; private set; }
        internal string Response { get; private set; }
        internal ReplayPoseCursorState State { get; private set; }
        internal string LastSeekPayload { get; private set; }
        internal long RequestTimestamp { get; private set; }
        internal long ResponseTimestamp { get; private set; }

        internal ReplayPoseCursor(int port, string bearer)
        {
            _endpoint = new Uri($"http://127.0.0.1:{port}/v1/replay-cursor");
            _bearer = bearer;
        }

        internal IEnumerator ReadState(Stopwatch clock) => Exchange(HttpMethod.Get, null, clock);

        internal IEnumerator Seek(ulong sequence, long timeNs, ReplayPoseReference reference, Stopwatch clock,
            int sendDelayMs = 0)
        {
            LastSeekPayload = JsonUtility.ToJson(new SeekPayload
            {
                sequence = checked((long)sequence),
                time = new ReplayPoseWireTime(timeNs),
                startTime = new ReplayPoseWireTime(reference.startNs),
                endTime = new ReplayPoseWireTime(reference.endNs)
            });
            return Exchange(HttpMethod.Post, LastSeekPayload, clock, sendDelayMs);
        }

        internal void CloseConnection() => _httpClient.Dispose();

        private IEnumerator Exchange(HttpMethod method, string payload, Stopwatch clock, int sendDelayMs = 0)
        {
            Status = 0;
            Response = "Request did not finish before the observation deadline.";
            State = null;
            RequestTimestamp = 0;
            ResponseTimestamp = 0;
            var remaining = BudgetSeconds - clock.Elapsed.TotalSeconds;
            if (remaining <= 0)
                yield break;

            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(remaining));
            RequestTimestamp = Stopwatch.GetTimestamp();
            var exchange = SendAsync(method, payload, cancellation.Token, sendDelayMs);
            while (!exchange.IsCompleted && clock.Elapsed.TotalSeconds < BudgetSeconds)
                yield return null;

            if (exchange.Status != TaskStatus.RanToCompletion)
            {
                cancellation.Cancel();
                Response = exchange.Exception?.GetBaseException().Message ?? Response;
                yield break;
            }

            (Status, Response, ResponseTimestamp) = exchange.Result;
            if (method != HttpMethod.Get || Status != 200)
                yield break;

            try
            {
                State = JsonUtility.FromJson<ReplayPoseCursorState>(Response);
            }
            catch (ArgumentException exception)
            {
                Response = $"Invalid replay status JSON: {exception.Message} | {Response}";
            }
        }

        private async Task<(int, string, long)> SendAsync(HttpMethod method, string payload,
            CancellationToken cancellation, int sendDelayMs)
        {
            using var request = new HttpRequestMessage(method, _endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _bearer);
            if (payload != null)
                request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

            if (sendDelayMs > 0)
                await Task.Delay(sendDelayMs, cancellation).ConfigureAwait(false);
            using var reply = await _httpClient.SendAsync(request, cancellation).ConfigureAwait(false);
            var received = Stopwatch.GetTimestamp();
            return ((int)reply.StatusCode, await reply.Content.ReadAsStringAsync().ConfigureAwait(false), received);
        }
    }
}
