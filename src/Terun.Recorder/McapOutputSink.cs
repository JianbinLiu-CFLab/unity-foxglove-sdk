// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder
// Purpose: Independent MCAP recording sink with shared size/duration rotation and fatal IO reporting.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;

namespace Terun.Recorder
{
    /// <summary>Records all samples (server and client inbound) to rotating, independently readable MCAP files.</summary>
    public sealed class McapOutputSink : QueuedRecorderSink
    {
        public const string SinkName = "mcap";

        internal const string ScalarSchemaName = "terun.Scalar";
        internal const string ScalarSchemaJson = "{\"type\":\"object\",\"properties\":{\"value\":{\"type\":\"number\"}}}";
        internal const string BooleanSchemaName = "terun.Boolean";
        internal const string BooleanSchemaJson = "{\"type\":\"object\",\"properties\":{\"value\":{\"type\":\"boolean\"}}}";
        internal const string TextSchemaName = "terun.Text";
        internal const string TextSchemaJson = "{\"type\":\"object\",\"properties\":{\"text\":{\"type\":\"string\"},\"level\":{\"type\":\"string\"}}}";
        internal const string PoseSchemaName = "terun.Pose";
        internal const string PoseSchemaJson = "{\"type\":\"object\",\"properties\":{\"translation\":{\"type\":\"object\",\"properties\":{\"x\":{\"type\":\"number\"},\"y\":{\"type\":\"number\"},\"z\":{\"type\":\"number\"}}},\"rotation\":{\"type\":\"object\",\"properties\":{\"x\":{\"type\":\"number\"},\"y\":{\"type\":\"number\"},\"z\":{\"type\":\"number\"},\"w\":{\"type\":\"number\"}}}}}";

        private readonly FileRotationPolicy _rotation;
        private readonly string _compression;
        private readonly int _chunkSizeBytes;
        private readonly bool _usesDefaultFileStream;
        private readonly Func<string, Stream> _streamFactory;
        private readonly Action<string> _beforeFileOpen;
        private readonly Dictionary<ChannelDescriptor, uint> _channelIds = new Dictionary<ChannelDescriptor, uint>();
        private readonly List<(uint Id, ChannelDescriptor Descriptor)> _registeredChannels =
            new List<(uint Id, ChannelDescriptor Descriptor)>();

        private Stream _stream;
        private McapRecorder _recorder;
        private SegmentErrorTracker _segmentErrors;
        private string _activePath;
        private int _segmentIndex;
        private long _fileStartNs;
        private long _fileMessageCount;
        private long _pendingBytesEstimate;
        private long _lastStreamPosition;
        private uint _nextChannelId = 1;

        public McapOutputSink(
            RecorderOptions options,
            Action<string, Exception> onFatalFault)
            : base(SinkName, options.MaxQueueMessagesPerOutput, onFatalFault)
        {
            _rotation = options.Rotation ?? new FileRotationPolicy();
            _compression = RecorderOptions.NormalizeMcapCompression(options.McapCompression);
            _chunkSizeBytes = ResolveChunkSizeBytes(options.McapChunkSizeBytes, _rotation.MaxFileBytes);
            _usesDefaultFileStream = options.McapStreamFactory == null;
            _beforeFileOpen = options.BeforeMcapFileOpen;
            _streamFactory = options.McapStreamFactory
                             ?? (path => new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read));
        }

        public List<string> CompletedFiles { get; } = new List<string>();

        protected override void OnStarting()
        {
            if (_usesDefaultFileStream)
            {
                var dir = Path.GetFullPath(string.IsNullOrWhiteSpace(_rotation.OutputDirectory) ? "." : _rotation.OutputDirectory);
                Directory.CreateDirectory(dir);
            }
        }

        protected override void WriteSample(RecorderSample sample)
        {
            var estimatedBytes = GetEstimatedFileBytes();
            if (_recorder != null && _rotation.ShouldRotate(_fileStartNs, sample.TimestampNs, estimatedBytes, _fileMessageCount))
            {
                CloseCurrentSegment(completed: true);
                OpenNextSegment(sample.TimestampNs);
            }

            if (_recorder == null)
                OpenNextSegment(sample.TimestampNs);

            if (_fileMessageCount == 0)
                _fileStartNs = sample.TimestampNs;

            var logNs = sample.TimestampNsUnsigned;
            if (sample.FromClientInbound)
            {
                _recorder.WriteClientMessage(
                    sample.SourceClientId,
                    sample.SourceChannelId,
                    logNs,
                    sample.RawPayload ?? Array.Empty<byte>(),
                    sample.Topic,
                    sample.Encoding ?? "json",
                    sample.SchemaName ?? string.Empty,
                    sample.SchemaEncoding ?? string.Empty,
                    sample.SchemaContent ?? string.Empty);
                _pendingBytesEstimate += sample.EstimateByteSize();
            }
            else
            {
                var (channelId, payload) = EncodeServerSample(sample);
                _recorder.WriteMessage(channelId, logNs, payload);
                _pendingBytesEstimate += 24 + payload.LongLength;
            }

            var recordedError = _segmentErrors?.LastError;
            if (!string.IsNullOrEmpty(recordedError))
                throw new IOException(recordedError);

            UpdateStreamPositionEstimate(resetPending: true);
            _fileMessageCount++;
            IncrementWritten();
        }

        protected override void OnStopping()
        {
            CloseCurrentSegment(completed: _fileMessageCount > 0 && !IsFaulted);
        }

        protected override bool IsFatalError(Exception ex)
            => ex is IOException || ex is UnauthorizedAccessException;

        protected override bool IsStopTimeoutFatal => true;

        internal static (string Encoding, string SchemaName, string SchemaEncoding, string SchemaContent, byte[] Payload)
            EncodeSamplePayload(RecorderSample sample)
        {
            switch (sample.Kind)
            {
                case RecorderSampleKind.Scalar:
                    return (
                        "json",
                        ScalarSchemaName,
                        "jsonschema",
                        ScalarSchemaJson,
                        Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { value = sample.ScalarValue })));
                case RecorderSampleKind.Boolean:
                    return (
                        "json",
                        BooleanSchemaName,
                        "jsonschema",
                        BooleanSchemaJson,
                        Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { value = sample.BoolValue })));
                case RecorderSampleKind.Text:
                    return (
                        "json",
                        TextSchemaName,
                        "jsonschema",
                        TextSchemaJson,
                        Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { text = sample.TextValue, level = sample.LogLevel })));
                case RecorderSampleKind.Pose:
                    return (
                        "json",
                        PoseSchemaName,
                        "jsonschema",
                        PoseSchemaJson,
                        Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new
                        {
                            translation = new { x = sample.Tx, y = sample.Ty, z = sample.Tz },
                            rotation = new { x = sample.Qx, y = sample.Qy, z = sample.Qz, w = sample.Qw },
                        })));
                case RecorderSampleKind.Raw:
                    return (
                        sample.Encoding ?? "json",
                        sample.SchemaName ?? string.Empty,
                        sample.SchemaEncoding ?? string.Empty,
                        sample.SchemaContent ?? string.Empty,
                        sample.RawPayload ?? Array.Empty<byte>());
                default:
                    throw new NotSupportedException($"Unsupported sample kind: {sample.Kind}");
            }
        }

        private (uint ChannelId, byte[] Payload) EncodeServerSample(RecorderSample sample)
        {
            var (encoding, schemaName, schemaEncoding, schemaContent, payload) = EncodeSamplePayload(sample);
            var descriptor = new ChannelDescriptor(sample.Topic, encoding, schemaName, schemaEncoding, schemaContent);
            if (!_channelIds.TryGetValue(descriptor, out var channelId))
            {
                channelId = _nextChannelId++;
                _channelIds.Add(descriptor, channelId);
                _registeredChannels.Add((channelId, descriptor));
                _recorder.AddChannel(channelId, descriptor.Topic, descriptor.Encoding, descriptor.SchemaName, descriptor.SchemaEncoding, descriptor.SchemaContent);
                UpdateStreamPositionEstimate(resetPending: false);
            }
            return (channelId, payload);
        }

        private void OpenNextSegment(long startTimestampNs)
        {
            const int maxCollisionRetries = 64;
            for (var attempt = 0; attempt < maxCollisionRetries; attempt++)
            {
                var path = _rotation.NextSegmentPath(".mcap", ref _segmentIndex, DateTime.UtcNow);
                Stream stream = null;
                McapRecorder recorder = null;
                var tracker = new SegmentErrorTracker();
                try
                {
                    _beforeFileOpen?.Invoke(path);
                    stream = _streamFactory(path);
                    recorder = new McapRecorder(
                        stream,
                        logger: tracker,
                        new McapWriterOptions
                        {
                            ChunkSizeBytes = _chunkSizeBytes,
                            Compression = _compression,
                            EnableCrcs = true,
                            EnableDataCrcs = true,
                        },
                        leaveOpen: false);

                    foreach (var (id, desc) in _registeredChannels)
                    {
                        recorder.AddChannel(id, desc.Topic, desc.Encoding, desc.SchemaName, desc.SchemaEncoding, desc.SchemaContent);
                    }

                    _stream = stream;
                    _recorder = recorder;
                    _segmentErrors = tracker;
                    _activePath = path;
                    _fileStartNs = startTimestampNs;
                    _fileMessageCount = 0;
                    _pendingBytesEstimate = 0;
                    _lastStreamPosition = stream.CanSeek ? stream.Position : 0;
                    SetActiveFilePath(path);
                    return;
                }
                catch (IOException) when (_usesDefaultFileStream && stream == null && File.Exists(path) && attempt + 1 < maxCollisionRetries)
                {
                    try { recorder?.Dispose(); } catch { }
                    try { stream?.Dispose(); } catch { }
                }
                catch
                {
                    try { recorder?.Dispose(); } catch { }
                    try { stream?.Dispose(); } catch { }
                    throw;
                }
            }
        }

        private void CloseCurrentSegment(bool completed)
        {
            var recorder = _recorder;
            var stream = _stream;
            var tracker = _segmentErrors;
            var path = _activePath;
            _recorder = null;
            _stream = null;
            _segmentErrors = null;
            _activePath = null;
            _fileMessageCount = 0;
            _pendingBytesEstimate = 0;
            _lastStreamPosition = 0;
            SetActiveFilePath(null);

            if (recorder == null && stream == null)
                return;

            Exception closeError = null;
            try
            {
                recorder?.Close();
            }
            catch (Exception ex)
            {
                closeError = ex;
            }
            finally
            {
                try { recorder?.Dispose(); } catch { }
                try { stream?.Dispose(); } catch { }
            }

            if (closeError == null && !string.IsNullOrEmpty(tracker?.LastError))
                closeError = new IOException(tracker.LastError);

            if (closeError != null)
                throw closeError;

            if (completed && !string.IsNullOrEmpty(path))
            {
                lock (CompletedFiles)
                    CompletedFiles.Add(path);
                IncrementFilesCompleted();
            }
        }

        private long GetEstimatedFileBytes()
        {
            UpdateStreamPositionEstimate(resetPending: false);
            return _lastStreamPosition + _pendingBytesEstimate;
        }

        private void UpdateStreamPositionEstimate(bool resetPending)
        {
            if (_stream == null || !_stream.CanSeek)
                return;
            var currentPos = _stream.Position;
            if (currentPos > _lastStreamPosition)
            {
                _lastStreamPosition = currentPos;
                if (resetPending)
                    _pendingBytesEstimate = 0;
            }
        }

        private static int ResolveChunkSizeBytes(int configured, long maxFileBytes)
        {
            var baseSize = configured > 0 ? configured : McapRecorder.DefaultChunkSizeBytes;
            if (maxFileBytes <= 0)
                return baseSize;
            var halfCap = maxFileBytes / 2;
            var clamped = Math.Min(baseSize, halfCap > 0 ? (int)Math.Min(halfCap, int.MaxValue) : 1024);
            return Math.Max(1024, clamped);
        }

        private sealed class SegmentErrorTracker : IFoxgloveLogger
        {
            private string _lastError;

            public string LastError => Volatile.Read(ref _lastError);

            public void LogWarning(string message) { }

            public void LogError(string message)
            {
                if (!string.IsNullOrEmpty(message))
                    Interlocked.CompareExchange(ref _lastError, message, null);
            }
        }

        private readonly struct ChannelDescriptor : IEquatable<ChannelDescriptor>
        {
            public readonly string Topic;
            public readonly string Encoding;
            public readonly string SchemaName;
            public readonly string SchemaEncoding;
            public readonly string SchemaContent;

            public ChannelDescriptor(string topic, string encoding, string schemaName, string schemaEncoding, string schemaContent)
            {
                Topic = topic;
                Encoding = encoding;
                SchemaName = schemaName;
                SchemaEncoding = schemaEncoding;
                SchemaContent = schemaContent;
            }

            public bool Equals(ChannelDescriptor other)
                => string.Equals(Topic, other.Topic, StringComparison.Ordinal)
                   && string.Equals(Encoding, other.Encoding, StringComparison.Ordinal)
                   && string.Equals(SchemaName, other.SchemaName, StringComparison.Ordinal)
                   && string.Equals(SchemaEncoding, other.SchemaEncoding, StringComparison.Ordinal)
                   && string.Equals(SchemaContent, other.SchemaContent, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is ChannelDescriptor other && Equals(other);

            public override int GetHashCode()
                => HashCode.Combine(Topic, Encoding, SchemaName, SchemaEncoding, SchemaContent);
        }
    }
}
