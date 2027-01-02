// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder
// Purpose: Independent Rerun live gRPC output sink.

using System;
using System.Threading;
using Unity.RerunSDK.Core;

namespace Terun.Recorder
{
    /// <summary>Streams supported samples (Scalars, TextLog, Transform3D) to a live Rerun gRPC server independently of RRD recording.</summary>
    public sealed class RerunLiveOutputSink : QueuedRecorderSink
    {
        public const string SinkName = "rerun-live";

        private readonly RecorderOptions _options;
        private readonly ClientMessageTranslator _translator;
        private RerunOutputSession _session;
        private long _finalLiveDropped;
        private long _finalLiveErrors;
        private string _finalLiveLastError = string.Empty;
        private volatile RerunLiveState _finalLiveState = RerunLiveState.Disconnected;

        public RerunLiveOutputSink(
            RecorderOptions options,
            ClientMessageTranslator translator,
            Action<string, Exception> onFatalFault)
            : base(SinkName, options.MaxQueueMessagesPerOutput, onFatalFault)
        {
            _options = options;
            _translator = translator ?? new ClientMessageTranslator();
        }

        public RerunLiveState LiveState => _session?.LiveDiagnostics.LiveState ?? _finalLiveState;

        protected override void OnStarting()
        {
            _session = new RerunOutputSession(new RerunOutputSessionOptions
            {
                OutputMode = RerunOutputMode.LiveOnly,
                ApplicationId = _options.RerunApplicationId,
                GrpcEndpoint = _options.RerunGrpcEndpoint,
                AuthToken = _options.RerunAuthToken,
                ExpectedServerCertSha256 = _options.RerunExpectedServerCertSha256,
                AllowInsecureRemoteEndpoint = _options.AllowInsecureRemoteRerunEndpoint,
                WriteViewCoordinates = _options.RerunWriteViewCoordinates,
                MaximumLiveQueueMessages = Math.Max(16, _options.MaxQueueMessagesPerOutput),
                ShutdownTimeoutMilliseconds = _options.ShutdownTimeoutMilliseconds,
                Reconnect = true,
            });
        }

        protected override void WriteSample(RecorderSample sample)
        {
            var session = _session;
            if (session == null)
                return;

            var target = ResolveRerunSample(sample, _translator);
            if (target == null)
                return;

            var beforeDrops = session.LiveDiagnostics.DroppedCount;
            var accepted = WriteRerunSample(session, target);
            if (accepted)
                IncrementWritten();
            else if (session.LiveDiagnostics.DroppedCount == beforeDrops)
                IncrementDropped();
        }

        protected override void OnStopping()
        {
            var session = _session;
            if (session == null)
                return;

            try
            {
                session.Stop();
                var live = session.LiveDiagnostics;
                Interlocked.Exchange(ref _finalLiveDropped, live.DroppedCount + live.WriteTimeoutCount);
                var err = live.LastError ?? string.Empty;
                Volatile.Write(ref _finalLiveLastError, err);
                if (!string.IsNullOrEmpty(err) || live.WriteTimeoutCount > 0)
                    Interlocked.Exchange(ref _finalLiveErrors, 1L);
                _finalLiveState = live.LiveState;
            }
            finally
            {
                _session = null;
                session.Dispose();
            }
        }

        public override RecorderBackendStats GetStatsSnapshot()
        {
            var stats = base.GetStatsSnapshot();
            var session = _session;
            if (session != null)
            {
                var live = session.LiveDiagnostics;
                stats.Dropped += live.DroppedCount + live.WriteTimeoutCount;
                if (!string.IsNullOrEmpty(live.LastError) || live.WriteTimeoutCount > 0)
                    stats.Errors = Math.Max(stats.Errors, 1L);
                if (string.IsNullOrEmpty(stats.LastError) && !string.IsNullOrEmpty(live.LastError))
                    stats.LastError = live.LastError;
            }
            else
            {
                stats.Dropped += Interlocked.Read(ref _finalLiveDropped);
                stats.Errors += Interlocked.Read(ref _finalLiveErrors);
                var finalErr = Volatile.Read(ref _finalLiveLastError);
                if (string.IsNullOrEmpty(stats.LastError) && !string.IsNullOrEmpty(finalErr))
                    stats.LastError = finalErr;
            }
            return stats;
        }

        internal static RecorderSample ResolveRerunSample(RecorderSample sample, ClientMessageTranslator translator)
        {
            if (sample.Kind != RecorderSampleKind.Raw)
                return sample;
            return translator.TryTranslateForRerun(sample.Topic, sample.Encoding, sample.RawPayload, sample.TimestampNs, out var translated)
                ? translated
                : null;
        }

        internal static bool WriteRerunSample(RerunOutputSession session, RecorderSample sample)
        {
            var snapshot = RerunTimelineSnapshot.Create(sample.TimestampNs);
            switch (sample.Kind)
            {
                case RecorderSampleKind.Scalar:
                case RecorderSampleKind.Boolean:
                    return session.WriteScalar(sample.Topic, sample.ScalarValue, snapshot);
                case RecorderSampleKind.Text:
                    return session.WriteTextLog(sample.Topic, sample.TextValue, sample.LogLevel, snapshot);
                case RecorderSampleKind.Pose:
                    return session.WriteTransform3D(
                        sample.Topic,
                        sample.Tx,
                        sample.Ty,
                        sample.Tz,
                        sample.Qx,
                        sample.Qy,
                        sample.Qz,
                        sample.Qw,
                        snapshot);
                default:
                    return false;
            }
        }
    }
}
