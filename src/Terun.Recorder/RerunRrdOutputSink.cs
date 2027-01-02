// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder
// Purpose: Independent rotating Rerun .rrd file sink using the shared FileRotationPolicy.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Unity.RerunSDK.Core;

namespace Terun.Recorder
{
    /// <summary>Records supported samples to rotating, independently readable .rrd files.</summary>
    public sealed class RerunRrdOutputSink : QueuedRecorderSink
    {
        public const string SinkName = "rerun-rrd";

        private readonly RecorderOptions _options;
        private readonly FileRotationPolicy _rotation;
        private readonly ClientMessageTranslator _translator;

        private RerunOutputSession _session;
        private string _activePath;
        private int _segmentIndex;
        private long _fileStartNs;
        private long _fileMessageCount;
        private long _fileEstimatedBytes;
        private long _finalSessionDropped;
        private string _finalSessionError = string.Empty;

        public RerunRrdOutputSink(
            RecorderOptions options,
            ClientMessageTranslator translator,
            Action<string, Exception> onFatalFault)
            : base(SinkName, options.MaxQueueMessagesPerOutput, onFatalFault)
        {
            _options = options;
            _rotation = options.Rotation ?? new FileRotationPolicy();
            _translator = translator ?? new ClientMessageTranslator();
        }

        public List<string> CompletedFiles { get; } = new List<string>();

        protected override void OnStarting()
        {
            var dir = Path.GetFullPath(string.IsNullOrWhiteSpace(_rotation.OutputDirectory) ? "." : _rotation.OutputDirectory);
            Directory.CreateDirectory(dir);
        }

        protected override void WriteSample(RecorderSample sample)
        {
            var target = RerunLiveOutputSink.ResolveRerunSample(sample, _translator);
            if (target == null)
                return;

            CheckSessionFault();

            var estimatedBytes = GetEstimatedFileBytes();
            if (_session != null && _rotation.ShouldRotate(_fileStartNs, target.TimestampNs, estimatedBytes, _fileMessageCount))
            {
                CloseCurrentSegment(completed: true);
                OpenNextSegment(target.TimestampNs);
            }

            if (_session == null)
                OpenNextSegment(target.TimestampNs);

            if (_fileMessageCount == 0)
                _fileStartNs = target.TimestampNs;

            var accepted = RerunLiveOutputSink.WriteRerunSample(_session, target);
            CheckSessionFault();

            if (accepted)
            {
                _fileMessageCount++;
                _fileEstimatedBytes += target.EstimateByteSize();
                IncrementWritten();
            }
            else
            {
                IncrementDropped();
            }
        }

        protected override void OnIdle()
        {
            CheckSessionFault();
        }

        protected override void OnStopping()
        {
            CloseCurrentSegment(completed: _fileMessageCount > 0 && !IsFaulted);
        }

        public override RecorderBackendStats GetStatsSnapshot()
        {
            var stats = base.GetStatsSnapshot();
            var session = _session;
            if (session != null)
            {
                var diag = session.Diagnostics;
                stats.Dropped += Interlocked.Read(ref _finalSessionDropped) + diag.Dropped;
                if (diag.IsRunning && !string.IsNullOrEmpty(session.FilePath))
                    stats.ActiveFilePath = session.FilePath;
                var diagError = !string.IsNullOrEmpty(diag.LastError) ? diag.LastError : diag.LastEncodingError;
                if (string.IsNullOrEmpty(stats.LastError) && !string.IsNullOrEmpty(diagError))
                    stats.LastError = diagError;
            }
            else
            {
                stats.Dropped += Interlocked.Read(ref _finalSessionDropped);
                var err = Volatile.Read(ref _finalSessionError);
                if (string.IsNullOrEmpty(stats.LastError) && !string.IsNullOrEmpty(err))
                    stats.LastError = err;
            }
            return stats;
        }

        protected override bool IsFatalError(Exception ex)
            => ex is IOException || ex is UnauthorizedAccessException;

        protected override bool IsStopTimeoutFatal => true;

        private void OpenNextSegment(long startTimestampNs)
        {
            var path = _rotation.NextSegmentPath(".rrd", ref _segmentIndex, DateTime.UtcNow);
            if (_options.RrdSegmentPathOverride != null)
                path = _options.RrdSegmentPathOverride(path);

            var innerTimeoutMs = _options.ShutdownTimeoutMilliseconds > 500
                ? _options.ShutdownTimeoutMilliseconds - 250
                : _options.ShutdownTimeoutMilliseconds;
            _session = new RerunOutputSession(new RerunOutputSessionOptions
            {
                OutputMode = RerunOutputMode.FileOnly,
                RrdPath = path,
                KeepExistingFiles = true,
                ApplicationId = _options.RerunApplicationId,
                RecordingCompression = _options.RerunCompression,
                WriteViewCoordinates = _options.RerunWriteViewCoordinates,
                MaximumQueueMessages = Math.Max(16, _options.MaxQueueMessagesPerOutput),
                ShutdownTimeoutMilliseconds = innerTimeoutMs,
            });
            _activePath = path;
            _fileStartNs = startTimestampNs;
            _fileMessageCount = 0;
            _fileEstimatedBytes = 0;
            SetActiveFilePath(path);
        }

        private void CloseCurrentSegment(bool completed)
        {
            var session = _session;
            var path = _activePath;
            _activePath = null;
            _fileMessageCount = 0;
            _fileEstimatedBytes = 0;
            SetActiveFilePath(null);

            if (session == null)
                return;

            string faultMessage = null;
            string actualPath = path;
            try
            {
                session.Stop();
                if (!string.IsNullOrEmpty(session.FilePath))
                    actualPath = session.FilePath;
                var diag = session.Diagnostics;
                Interlocked.Add(ref _finalSessionDropped, diag.Dropped);
                var diagErr = !string.IsNullOrEmpty(diag.LastError) ? diag.LastError : diag.LastEncodingError;
                if (!string.IsNullOrEmpty(diagErr))
                    Volatile.Write(ref _finalSessionError, diagErr);

                if (diag.IsFaulted)
                {
                    faultMessage = string.IsNullOrEmpty(diag.LastError)
                        ? "Rerun RRD recording session reported a storage fault."
                        : diag.LastError;
                }
            }
            finally
            {
                _session = null;
                session.Dispose();
            }

            if (faultMessage != null)
                throw new IOException(faultMessage);

            if (completed && !IsFaulted && !string.IsNullOrEmpty(actualPath))
            {
                lock (CompletedFiles)
                    CompletedFiles.Add(actualPath);
                IncrementFilesCompleted();
            }
        }

        private void CheckSessionFault()
        {
            var session = _session;
            if (session == null)
                return;
            var diag = session.Diagnostics;
            if (diag.IsFaulted)
            {
                throw new IOException(string.IsNullOrEmpty(diag.LastError)
                    ? "Rerun RRD recording session reported a storage fault."
                    : diag.LastError);
            }
        }

        private long GetEstimatedFileBytes()
        {
            long diskBytes = 0;
            var session = _session;
            var path = session != null && session.Diagnostics.IsRunning ? session.FilePath : null;
            if (!string.IsNullOrEmpty(path))
            {
                try
                {
                    var info = new FileInfo(path);
                    if (info.Exists)
                        diskBytes = info.Length;
                }
                catch { }
            }
            return Math.Max(diskBytes, _fileEstimatedBytes);
        }
    }
}
