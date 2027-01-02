// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder
// Purpose: Independent Rerun live gRPC output sink.

using System;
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

        public RerunLiveOutputSink(
            RecorderOptions options,
            ClientMessageTranslator translator,
            Action<string, Exception> onFatalFault)
            : base(SinkName, options.MaxQueueMessagesPerOutput, onFatalFault)
        {
            _options = options;
            _translator = translator ?? new ClientMessageTranslator();
        }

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
            if (_session == null)
                return;

            var target = ResolveRerunSample(sample, _translator);
            if (target == null)
                return;

            var accepted = WriteRerunSample(_session, target);
            if (accepted)
                IncrementWritten();
            else
                IncrementDropped();
        }

        protected override void OnStopping()
        {
            var session = _session;
            _session = null;
            if (session == null)
                return;

            try
            {
                session.Flush();
                session.Stop();
            }
            finally
            {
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
                if (string.IsNullOrEmpty(stats.LastError) && !string.IsNullOrEmpty(live.LastError))
                    stats.LastError = live.LastError;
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
