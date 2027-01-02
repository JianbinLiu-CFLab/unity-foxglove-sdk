// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: src/Terun.Recorder
// Purpose: Defines the unified sample model and input interface shared by Foxglove and Rerun outputs.

using System;

namespace Terun.Recorder
{
    /// <summary>Supported logical payload kinds produced by recorder inputs.</summary>
    public enum RecorderSampleKind
    {
        Scalar = 0,
        Boolean = 1,
        Text = 2,
        Pose = 3,
        Raw = 4
    }

    /// <summary>
    /// Single timestamped sample captured once and fanned out independently to each enabled backend.
    /// </summary>
    public sealed class RecorderSample
    {
        public RecorderSampleKind Kind { get; private set; }
        public string Topic { get; private set; }
        public long TimestampNs { get; private set; }
        public double ScalarValue { get; private set; }
        public bool BoolValue { get; private set; }
        public string TextValue { get; private set; }
        public string LogLevel { get; private set; }
        public float Tx { get; private set; }
        public float Ty { get; private set; }
        public float Tz { get; private set; }
        public float Qx { get; private set; }
        public float Qy { get; private set; }
        public float Qz { get; private set; }
        public float Qw { get; private set; }
        public string Encoding { get; private set; }
        public string SchemaName { get; private set; }
        public string SchemaEncoding { get; private set; }
        public string SchemaContent { get; private set; }
        public byte[] RawPayload { get; private set; }
        public bool FromClientInbound { get; private set; }
        public uint SourceClientId { get; private set; }
        public uint SourceChannelId { get; private set; }

        public ulong TimestampNsUnsigned => TimestampNs >= 0 ? (ulong)TimestampNs : 0UL;

        public long EstimateByteSize()
        {
            switch (Kind)
            {
                case RecorderSampleKind.Scalar:
                case RecorderSampleKind.Boolean:
                    return 256;
                case RecorderSampleKind.Text:
                    return 256 + (TextValue?.Length ?? 0) * 3L;
                case RecorderSampleKind.Pose:
                    return 512;
                case RecorderSampleKind.Raw:
                    return 256 + (RawPayload?.LongLength ?? 0L);
                default:
                    return 256;
            }
        }

        public static RecorderSample CreateScalar(string topic, double value, long timestampNs)
            => new RecorderSample
            {
                Kind = RecorderSampleKind.Scalar,
                Topic = NormalizeTopic(topic),
                TimestampNs = timestampNs,
                ScalarValue = value,
            };

        public static RecorderSample CreateBoolean(string topic, bool value, long timestampNs)
            => new RecorderSample
            {
                Kind = RecorderSampleKind.Boolean,
                Topic = NormalizeTopic(topic),
                TimestampNs = timestampNs,
                BoolValue = value,
                ScalarValue = value ? 1.0 : 0.0,
            };

        public static RecorderSample CreateText(string topic, string text, string level, long timestampNs)
            => new RecorderSample
            {
                Kind = RecorderSampleKind.Text,
                Topic = NormalizeTopic(topic),
                TimestampNs = timestampNs,
                TextValue = text ?? string.Empty,
                LogLevel = string.IsNullOrWhiteSpace(level) ? "INFO" : level.Trim(),
            };

        public static RecorderSample CreatePose(
            string topic,
            float tx,
            float ty,
            float tz,
            float qx,
            float qy,
            float qz,
            float qw,
            long timestampNs)
            => new RecorderSample
            {
                Kind = RecorderSampleKind.Pose,
                Topic = NormalizeTopic(topic),
                TimestampNs = timestampNs,
                Tx = tx,
                Ty = ty,
                Tz = tz,
                Qx = qx,
                Qy = qy,
                Qz = qz,
                Qw = qw,
            };

        public static RecorderSample CreateRaw(
            string topic,
            string encoding,
            byte[] payload,
            long timestampNs,
            string schemaName = "",
            string schemaEncoding = "",
            string schemaContent = "",
            bool fromClientInbound = false,
            uint sourceClientId = 0,
            uint sourceChannelId = 0)
        {
            var copy = payload == null ? Array.Empty<byte>() : (byte[])payload.Clone();
            return new RecorderSample
            {
                Kind = RecorderSampleKind.Raw,
                Topic = NormalizeTopic(topic),
                TimestampNs = timestampNs,
                Encoding = string.IsNullOrWhiteSpace(encoding) ? "json" : encoding.Trim(),
                SchemaName = schemaName ?? string.Empty,
                SchemaEncoding = schemaEncoding ?? string.Empty,
                SchemaContent = schemaContent ?? string.Empty,
                RawPayload = copy,
                FromClientInbound = fromClientInbound,
                SourceClientId = sourceClientId,
                SourceChannelId = sourceChannelId,
            };
        }

        public static string NormalizeTopic(string topic)
        {
            if (string.IsNullOrWhiteSpace(topic))
                throw new ArgumentException("Topic cannot be empty.", nameof(topic));
            var trimmed = topic.Trim();
            return trimmed.StartsWith("/", StringComparison.Ordinal) ? trimmed : "/" + trimmed;
        }
    }

    /// <summary>Extensible input source contract for the headless recorder (host metrics, client WS, future OPC UA).</summary>
    public interface IRecorderInput : IDisposable
    {
        string Name { get; }
        void Start(Action<RecorderSample> emit);
        void Stop();
    }
}
