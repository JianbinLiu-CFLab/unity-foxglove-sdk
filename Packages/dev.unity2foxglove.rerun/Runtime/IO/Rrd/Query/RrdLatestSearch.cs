// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd/Query
// Purpose: Finds the latest value of every column at a point in time.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Apache.Arrow;
using Unity.RerunSDK.Core;
using Unity.RerunSDK.Encoding;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>
    /// Every column of an entity has its own latest value. Static values hide all others, and Clear hides the older values of
    /// its entity and, if it is recursive, of the entities below. They stay hidden if other Clears follow. The Viewer handles
    /// poses like this, but its data queries only use the newest Clear of every entity.
    /// </summary>
    internal sealed class RrdLatestSearch
    {
        internal const string ClearColumn = "Clear:is_recursive";

        private readonly RrdDataLoader _loader;
        private readonly long _time;
        private readonly string _timeline;
        private readonly IReadOnlyCollection<string>? _columns;
        private readonly bool _withCleared;

        /// <summary>Chunks of the current entity, because its columns often are in the same chunk.</summary>
        private readonly Dictionary<long, RrdChunk> _chunks = new Dictionary<long, RrdChunk>();
        private long _chunkBytes;
        private readonly Dictionary<(string Entity, bool OnlyRecursive), RrdRowAge?> _clears = new Dictionary<(string, bool), RrdRowAge?>();
        private RrdValue? _found;

        internal RrdLatestSearch(RrdDataLoader loader, long time, string timeline, IReadOnlyCollection<string>? columns, bool withCleared)
        {
            _loader = loader;
            _time = time;
            _timeline = timeline;
            _columns = columns;
            _withCleared = withCleared;
        }

        internal IEnumerable<RrdQueryStep<RrdValue>> Steps(IEnumerable<string> entities)
        {
            foreach (var entity in entities)
            {
                ForgetChunks();
                RrdRowAge? clear = null;
                for (var path = _withCleared ? null : entity; path != null; path = ParentOf(path))
                {
                    var key = (path, path != entity);
                    if (!_clears.ContainsKey(key))
                    {
                        foreach (var bytes in Find(path, ClearColumn, onlyRecursiveClears: path != entity))
                            yield return RrdQueryStep<RrdValue>.Read(bytes);
                        // Only the age, because a value keeps its whole chunk in memory.
                        _clears[key] = _found?.Age;
                    }
                    if (_clears[key] is RrdRowAge other && (clear == null || other.CompareTo(clear.Value) > 0)) clear = other;
                }

                foreach (var name in _loader.ColumnNamesOf(entity).Where(name => _columns == null || _columns.Contains(name)))
                {
                    foreach (var bytes in Find(entity, name)) yield return RrdQueryStep<RrdValue>.Read(bytes);
                    if (_found == null || (name != ClearColumn && clear != null && _found.Age.CompareTo(clear.Value) <= 0)) continue;
                    yield return RrdQueryStep<RrdValue>.Found(_found, RrdValues.BytesOf(_found.Column, _found.Row));
                    if (!_withCleared || name != ClearColumn || IsRecursive(_found.Items)) continue;
                    foreach (var bytes in Find(entity, name, onlyRecursiveClears: true)) yield return RrdQueryStep<RrdValue>.Read(bytes);
                    if (_found != null) yield return RrdQueryStep<RrdValue>.Found(_found, RrdValues.BytesOf(_found.Column, _found.Row));
                }
            }
        }

        /// <summary>Sets _found. Announces the size of every chunk that it is about to read.</summary>
        private IEnumerable<long> Find(string entity, string column, bool onlyRecursiveClears = false)
        {
            _found = null;
            var isStatic = _loader.ChunksOf(entity, column).Any(pair => pair.Column.IsStatic);
            foreach (var (entry, newest) in isStatic ? StaticChunks(entity, column) : TimedChunks(entity, column, onlyRecursiveClears))
            {
                if (!isStatic && _found != null && _found.Age.Time > newest) yield break;
                if (!_chunks.TryGetValue(entry.Offset, out var chunk))
                {
                    yield return entry.Size;
                    chunk = _loader.Read(entry);
                    if (_chunkBytes + chunk.Bytes > _loader.MaximumOpenBytes) ForgetChunks();
                    _chunks[entry.Offset] = chunk;
                    _chunkBytes += chunk.Bytes;
                }
                var values = RrdDataLoader.ColumnOf(chunk, column);
                if (values == null)
                {
                    if (_columns != null) throw RrdDataLoader.UnsupportedColumn(chunk, column);
                    yield break;
                }
                KeepNewest(chunk, values, onlyRecursiveClears);
            }
        }

        private void ForgetChunks()
        {
            _chunks.Clear();
            _chunkBytes = 0;
        }

        private IEnumerable<(RrdChunkEntry Chunk, long Newest)> StaticChunks(string entity, string column)
            => _loader.ChunksOf(entity, column).Where(pair => pair.Column.IsStatic).Select(pair => (pair.Chunk, 0L));

        /// <summary>Returns the chunks that may have the latest value, and the time that their values cannot exceed, newest first.</summary>
        private IEnumerable<(RrdChunkEntry Chunk, long Newest)> TimedChunks(string entity, string column, bool onlyRecursiveClears)
        {
            var started = new List<(RrdChunkEntry Chunk, long Newest)>();
            var latestStart = long.MinValue;
            foreach (var (chunk, entry) in _loader.ChunksOf(entity, column))
            {
                if (!(entry.TimesOn(_timeline) is RrdTimeRange times) || times.First > _time) continue;
                latestStart = Math.Max(latestStart, times.First);
                started.Add((chunk, Math.Min(times.Last, _time)));
            }
            // A chunk has a value at its first time, so chunks that end before the latest start are out. But that value can be
            // a Clear that is not recursive.
            return started.Where(chunk => onlyRecursiveClears || chunk.Newest >= latestStart)
                .OrderByDescending(chunk => chunk.Newest).ThenByDescending(chunk => chunk.Chunk.Offset);
        }

        private void KeepNewest(RrdChunk chunk, RrdDataColumn column, bool onlyRecursiveClears)
        {
            var times = chunk.IsStatic ? null : RrdDataLoader.TimesOf(chunk, _timeline);
            for (var row = 0; row < chunk.RowCount; row++)
            {
                if ((times != null && times[row] > _time) || column.Values.IsNull(row)) continue;
                var age = new RrdRowAge(chunk.IsStatic, times == null ? 0 : times[row], chunk.RowIds[row]);
                if (_found != null && age.CompareTo(_found.Age) <= 0) continue;
                var value = new RrdValue(chunk.EntityPath, column, row, age);
                if (!onlyRecursiveClears || IsRecursive(value.Items)) _found = value;
            }
        }

        internal static bool IsRecursive(IArrowArray clear)
            => clear is BooleanArray flags && flags.Length > 0 && flags.GetValue(0) == true;

        /// <summary>Returns the path above, or null for the root.</summary>
        internal static string? ParentOf(string path) => path == "/" ? null : "/" + RerunEntityPath.ParentOf(path.Substring(1));
    }
}
