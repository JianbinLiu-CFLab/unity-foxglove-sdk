// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Remote
// Purpose: Re-emits local MCAP query results as self-contained MCAP streams for
// Remote Data Loader data responses.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace Unity.FoxgloveSDK.IO
{
    /// <summary>Writes a time-filtered MCAP response that ordinary MCAP readers can open.</summary>
    public static class RemoteMcapRangeWriter
    {
        /// <summary>Builds a self-contained MCAP stream for the requested inclusive log-time range.</summary>
        public static MemoryStream CreateSlice(string mcapPath, RemoteMcapRequest request, long maxInMemoryDataBytes)
            => CreateSlice(mcapPath, request, maxInMemoryDataBytes, CancellationToken.None);

        /// <summary>Builds a self-contained MCAP stream while observing cancellation.</summary>
        internal static MemoryStream CreateSlice(
            string mcapPath,
            RemoteMcapRequest request,
            long maxInMemoryDataBytes,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (mcapPath == null)
                throw new ArgumentNullException(nameof(mcapPath));

            using var input = File.OpenRead(mcapPath);
            return CreateSlice(input, request, maxInMemoryDataBytes, cancellationToken);
        }

        internal static MemoryStream CreateSlice(
            Stream input,
            RemoteMcapRequest request,
            long maxInMemoryDataBytes,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            request = request ?? new RemoteMcapRequest();
            using var loader = new McapDataLoader(input, leaveOpen: true);
            var initialization = loader.Initialize();
            cancellationToken.ThrowIfCancellationRequested();
            // Enumerate selected records forward-only so the response cap is
            // enforced as bytes are written instead of after an eager snapshot.
            var messages = loader.CreateLazyIterator(new McapDataLoaderQuery
            {
                StartTimeNs = request.StartTimeNs,
                EndTimeNs = request.EndTimeNs,
                MaxMessages = 0
            });

            var output = maxInMemoryDataBytes >= 0
                ? new BoundedMemoryStream(maxInMemoryDataBytes)
                : new MemoryStream();
            try
            {
                using (var recorder = new McapRecorder(
                    output,
                    null,
                    new McapWriterOptions { UseChunking = false },
                    leaveOpen: true))
                {
                    RegisterChannels(recorder, initialization);
                    ThrowIfOverCap(output, maxInMemoryDataBytes);
                    foreach (var message in messages)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        recorder.WriteMessagePreservingMcapMetadata(
                            message.ChannelId,
                            message.Sequence,
                            message.LogTime,
                            message.PublishTime,
                            message.Data);
                        ThrowIfOverCap(output, maxInMemoryDataBytes);
                    }

                    recorder.Close();
                    cancellationToken.ThrowIfCancellationRequested();
                    ThrowIfOverCap(output, maxInMemoryDataBytes);
                }
            }
            catch
            {
                output.Dispose();
                throw;
            }

            output.Position = 0;
            return output;
        }

        private static void RegisterChannels(McapRecorder recorder, McapDataLoaderInitialization initialization)
        {
            var schemas = BuildSchemaMap(initialization?.Schemas);
            var channels = initialization?.Channels == null
                ? new List<McapDataLoaderChannel>()
                : new List<McapDataLoaderChannel>(initialization.Channels);
            channels.Sort((left, right) => left.ChannelId.CompareTo(right.ChannelId));

            for (var i = 0; i < channels.Count; i++)
            {
                var channel = channels[i];
                if (channel == null)
                    continue;

                schemas.TryGetValue(channel.SchemaId, out var schema);
                recorder.AddChannelPreservingMcapId(
                    channel.ChannelId,
                    channel.ChannelId,
                    channel.Topic,
                    channel.MessageEncoding,
                    schema?.Name ?? string.Empty,
                    schema?.Encoding ?? string.Empty,
                    SchemaContentForRecorder(schema));
            }
        }

        private static Dictionary<ushort, McapDataLoaderSchema> BuildSchemaMap(List<McapDataLoaderSchema> schemas)
        {
            var result = new Dictionary<ushort, McapDataLoaderSchema>();
            if (schemas == null)
                return result;

            for (var i = 0; i < schemas.Count; i++)
            {
                var schema = schemas[i];
                if (schema != null)
                    result[schema.SchemaId] = schema;
            }

            return result;
        }

        private static string SchemaContentForRecorder(McapDataLoaderSchema schema)
        {
            if (schema == null || schema.Data == null || schema.Data.Length == 0)
                return string.Empty;

            return string.Equals(schema.Encoding, "protobuf", StringComparison.OrdinalIgnoreCase)
                ? Convert.ToBase64String(schema.Data)
                : Encoding.UTF8.GetString(schema.Data);
        }

        private static void ThrowIfOverCap(MemoryStream output, long maxInMemoryDataBytes)
        {
            if (maxInMemoryDataBytes >= 0 && output.Length > maxInMemoryDataBytes)
                throw new RemoteMcapRangeTooLargeException(
                    "Requested MCAP range exceeds the configured in-memory byte response cap.");
        }
    }

    /// <summary>
    /// A seekable in-memory sink that rejects a write before it can grow past
    /// the configured response budget.  The post-write checks in the range
    /// writer remain as a defensive invariant for seeks/overwrites.
    /// </summary>
    internal sealed class BoundedMemoryStream : MemoryStream
    {
        private readonly long _maximumLength;

        internal BoundedMemoryStream(long maximumLength)
            : base()
        {
            if (maximumLength < 0)
                throw new ArgumentOutOfRangeException(nameof(maximumLength));
            _maximumLength = maximumLength;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            EnsureWriteWithinBudget(count);
            base.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            EnsureWriteWithinBudget(buffer.Length);
            base.Write(buffer);
        }

        public override void WriteByte(byte value)
        {
            EnsureWriteWithinBudget(1);
            base.WriteByte(value);
        }

        public override void SetLength(long value)
        {
            if (value < 0 || value > _maximumLength)
                throw new RemoteMcapRangeTooLargeException(
                    "Requested MCAP range exceeds the configured in-memory byte response cap.");
            base.SetLength(value);
        }

        private void EnsureWriteWithinBudget(int count)
        {
            if (count < 0 || Position > _maximumLength - count)
                throw new RemoteMcapRangeTooLargeException(
                    "Requested MCAP range exceeds the configured in-memory byte response cap.");
        }
    }

    internal sealed class RemoteMcapRangeTooLargeException : InvalidOperationException
    {
        public RemoteMcapRangeTooLargeException(string message)
            : base(message)
        {
        }
    }
}
