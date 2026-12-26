// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd/Reading
// Purpose: Lists the chunks of a recording and reads single chunks.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>
    /// Reads chunks in any order. A file without a usable index is read once from start to end to list its chunks.
    /// Not thread-safe.
    /// </summary>
    internal sealed class RrdIndexedReader : IDisposable
    {
        private readonly RrdMessageReader _messages;

        private RrdIndexedReader(RrdMessageReader messages, List<RrdChunkEntry> chunks, List<string> warnings, bool hasIndex)
        {
            _messages = messages;
            Chunks = chunks;
            Warnings = warnings;
            HasIndex = hasIndex;
        }

        /// <summary>The chunks in the order of the file.</summary>
        internal IReadOnlyList<RrdChunkEntry> Chunks { get; }

        internal IReadOnlyList<string> Warnings { get; }

        internal RrdReadOptions Options => _messages.Options;

        /// <summary>False if the chunks were listed by reading the whole file.</summary>
        internal bool HasIndex { get; }

        /// <summary>The file ended inside a message. The listed chunks are complete.</summary>
        internal bool IsTruncated => _messages.IsTruncated;

        public void Dispose() => _messages.Dispose();

        /// <summary>Takes over the stream, which must support seeking.</summary>
        internal static RrdIndexedReader Open(Stream file, RrdReadOptions? options = null)
        {
            try
            {
                var messages = new RrdMessageReader(file, options);
                var warnings = new List<string>();
                var chunks = ReadIndex(messages, warnings);
                return new RrdIndexedReader(messages, chunks ?? ListChunks(messages, warnings), warnings, chunks != null);
            }
            catch
            {
                file.Dispose();
                throw;
            }
        }

        internal RrdChunk Read(RrdChunkEntry entry)
        {
            var chunk = _messages.DecodeChunk(_messages.ReadArrowMessage(entry.Offset, entry.Size), entry.Offset);
            if (!chunk.ChunkId.Equals(entry.ChunkId) || chunk.EntityPath != entry.EntityPath
                || chunk.IsStatic != entry.IsStatic || chunk.RowCount != entry.RowCount)
                throw new InvalidDataException($"The index describes another chunk at byte {entry.Offset}.");
            return chunk;
        }

        private static List<RrdChunkEntry>? ReadIndex(RrdMessageReader messages, List<string> warnings)
        {
            var others = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                var chunks = RrdFileIndex.Read(messages, others);
                foreach (var other in others) warnings.Add(RrdStreamingReader.WarningForOther(other));
                return chunks;
            }
            catch (Exception exception) when (!messages.Options.Strict
                && (exception is InvalidDataException || exception is NotSupportedException))
            {
                warnings.Add($"{exception.Message} The whole file is read instead.");
                return null;
            }
        }

        private static List<RrdChunkEntry> ListChunks(RrdMessageReader messages, List<string> warnings)
        {
            var reader = new RrdStreamingReader(messages);
            var chunks = new List<RrdChunkEntry>();
            while (reader.TryRead(out var chunk, out var place))
                chunks.Add(RrdChunkEntry.Of(chunk, place.Offset, place.Size));
            warnings.AddRange(reader.Warnings);
            return chunks;
        }
    }
}
