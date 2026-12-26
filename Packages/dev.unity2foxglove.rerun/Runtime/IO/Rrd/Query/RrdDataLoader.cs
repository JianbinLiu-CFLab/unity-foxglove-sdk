// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd/Query
// Purpose: Answers questions about the contents of a recording.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>
    /// Reads only the chunks that a question needs. Entities and columns are all of the recording unless they are named. Names
    /// that are not in the recording have no results. Not thread-safe.
    /// </summary>
    internal sealed class RrdDataLoader : IDisposable
    {
        /// <summary>The time at which Unity captured the data.</summary>
        internal const string UsualTimeline = "source_time";

        private readonly RrdIndexedReader _reader;
        private readonly ILookup<string, RrdChunkEntry> _chunks;
        private readonly ILookup<(string Entity, string Column), (RrdChunkEntry Chunk, RrdColumnEntry Column)> _chunksOfColumn;
        private readonly ILookup<string, string> _columnNames;

        private RrdDataLoader(RrdIndexedReader reader)
        {
            _reader = reader;
            _chunks = reader.Chunks.ToLookup(chunk => chunk.EntityPath, StringComparer.Ordinal);
            _chunksOfColumn = reader.Chunks.SelectMany(chunk => chunk.Columns.Select(column => (Chunk: chunk, Column: column)))
                .ToLookup(pair => (pair.Chunk.EntityPath, pair.Column.Name));
            Overview = new RrdOverview(reader.Chunks);
            _columnNames = Overview.Entities.SelectMany(entity => entity.Columns.Select(column => (entity.Path, column.Name)).Distinct())
                .ToLookup(pair => pair.Path, pair => pair.Name, StringComparer.Ordinal);
        }

        internal RrdOverview Overview { get; }
        internal bool HasIndex => _reader.HasIndex;
        internal bool IsTruncated => _reader.IsTruncated;
        internal IReadOnlyList<string> Warnings => _reader.Warnings;
        internal long MaximumOpenBytes => _reader.Options.MaximumOpenBytes;

        /// <summary>Takes over the stream, which must support seeking.</summary>
        internal static RrdDataLoader Open(Stream file, RrdReadOptions? options = null)
            => new RrdDataLoader(RrdIndexedReader.Open(file, options));

        public void Dispose() => _reader.Dispose();

        /// <summary>
        /// Finds the latest value of every column up to and including the time, as the Rerun Viewer shows it: static values hide
        /// all others and cleared values are left out, unless they are requested. Then the newest recursive Clear is returned too, if
        /// another Clear came after it. Sorted by entity and column.
        /// </summary>
        internal RrdQuery<RrdValue> ReadLatest(long time, string? timeline = null,
            IReadOnlyCollection<string>? entities = null, IReadOnlyCollection<string>? columns = null, bool withCleared = false)
            => new RrdQuery<RrdValue>(new RrdLatestSearch(this, time, TimelineOf(timeline), columns, withCleared).Steps(PathsOf(entities)));

        /// <summary>
        /// Finds the rows from the first to the last time, both included, sorted by time and row ID. Rows that clear an entity
        /// are results like all others. Columns with a static value are left out.
        /// </summary>
        internal RrdQuery<RrdRow> ReadRange(long first, long last, string? timeline = null,
            IReadOnlyCollection<string>? entities = null, IReadOnlyCollection<string>? columns = null)
            => new RrdQuery<RrdRow>(new RrdRangeSearch(this, first, last, TimelineOf(timeline), columns).Steps(PathsOf(entities)));

        internal IEnumerable<RrdChunkEntry> ChunksOf(string entity) => _chunks[entity];

        internal IEnumerable<(RrdChunkEntry Chunk, RrdColumnEntry Column)> ChunksOf(string entity, string column)
            => _chunksOfColumn[(entity, column)];

        /// <summary>Sorted by name.</summary>
        internal IEnumerable<string> ColumnNamesOf(string entity) => _columnNames[entity];

        internal RrdChunk Read(RrdChunkEntry entry) => _reader.Read(entry);

        /// <summary>Returns the times of a chunk that the index lists for the timeline.</summary>
        internal static long[] TimesOf(RrdChunk chunk, string timeline)
            => chunk.Timelines.FirstOrDefault(candidate => candidate.Name == timeline)?.Values
                ?? throw new InvalidDataException($"A chunk of {chunk.EntityPath} has no times on '{timeline}', but the index lists them.");

        /// <summary>Returns a column that the index lists, or null if its type is not supported.</summary>
        internal static RrdDataColumn? ColumnOf(RrdChunk chunk, string name)
        {
            var column = chunk.Columns.FirstOrDefault(candidate => candidate.Name == name);
            if (column == null && !chunk.UnsupportedColumns.Contains(name))
                throw new InvalidDataException($"A chunk of {chunk.EntityPath} has no column {name}, but the index lists it.");
            return column;
        }

        internal static NotSupportedException UnsupportedColumn(RrdChunk chunk, string column)
            => new NotSupportedException($"This package does not read the type of column {column} of {chunk.EntityPath}.");

        private IEnumerable<string> PathsOf(IReadOnlyCollection<string>? entities)
            => entities == null ? Overview.Entities.Select(entity => entity.Path)
                : entities.Select(RrdMessageReader.PathOf).Distinct().OrderBy(path => path, StringComparer.Ordinal).ToList();

        /// <summary>Returns null if the recording has only static data. Throws if it has other timelines.</summary>
        internal RrdTimeRange? TimesOn(string? timeline = null)
        {
            var name = TimelineOf(timeline);
            return Overview.Timelines.Where(range => range.Timeline == name).Select(range => (RrdTimeRange?)range).FirstOrDefault();
        }

        private string TimelineOf(string? timeline)
        {
            var name = timeline ?? UsualTimeline;
            var names = Overview.Timelines.Select(range => range.Timeline).ToList();
            if (names.Count > 0 && !names.Contains(name))
                throw new ArgumentException($"The recording has no timeline {name}. Choose one of: {string.Join(", ", names)}.", nameof(timeline));
            return name;
        }
    }
}
