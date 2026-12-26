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
using Unity.RerunSDK.Encoding;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>
    /// Every column of an entity has its own latest value. Static values hide all others, and Clear hides the older values of
    /// its entity and, if it is recursive, of the entities below.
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
        private readonly Dictionary<string, RrdValue?> _clears = new Dictionary<string, RrdValue?>(StringComparer.Ordinal);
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
                _chunks.Clear();
                RrdValue? clear = null;
                for (var path = _withCleared ? null : entity; path != null; path = ParentOf(path))
                {
                    if (!_clears.ContainsKey(path))
                    {
                        foreach (var bytes in Find(path, ClearColumn)) yield return RrdQueryStep<RrdValue>.Read(bytes);
                        _clears[path] = _found;
                    }
                    var other = _clears[path];
                    if (other != null && (path == entity || IsRecursive(other.Items)) && (clear == null || other.Age.CompareTo(clear.Age) > 0))
                        clear = other;
                }

                foreach (var name in _loader.ColumnNamesOf(entity).Where(name => _columns == null || _columns.Contains(name)))
                {
                    foreach (var bytes in Find(entity, name)) yield return RrdQueryStep<RrdValue>.Read(bytes);
                    if (_found != null && (name == ClearColumn || clear == null || _found.Age.CompareTo(clear.Age) > 0))
                        yield return RrdQueryStep<RrdValue>.Found(_found, RrdValues.BytesOf(_found.Column, _found.Row));
                }
            }
        }

        /// <summary>Sets _found. Announces the size of every chunk that it is about to read.</summary>
        private IEnumerable<long> Find(string entity, string column)
        {
            _found = null;
            var isStatic = _loader.ChunksOf(entity, column).Any(pair => pair.Column.IsStatic);
            foreach (var (entry, newest) in isStatic ? StaticChunks(entity, column) : TimedChunks(entity, column))
            {
                if (!isStatic && _found != null && _found.Age.Time > newest) yield break;
                if (!_chunks.TryGetValue(entry.Offset, out var chunk))
                {
                    yield return entry.Size;
                    _chunks[entry.Offset] = chunk = _loader.Read(entry);
                }
                if (chunk.UnsupportedColumns.Contains(column))
                {
                    if (_columns != null) throw RrdDataLoader.UnsupportedColumn(chunk, column);
                    yield break;
                }
                KeepNewest(chunk, column);
            }
        }

        private IEnumerable<(RrdChunkEntry Chunk, long Newest)> StaticChunks(string entity, string column)
            => _loader.ChunksOf(entity, column).Where(pair => pair.Column.IsStatic).Select(pair => (pair.Chunk, 0L));

        /// <summary>Returns the chunks that may have the latest value, and the time that their values cannot exceed, newest first.</summary>
        private IEnumerable<(RrdChunkEntry Chunk, long Newest)> TimedChunks(string entity, string column)
        {
            var started = new List<(RrdChunkEntry Chunk, long Newest)>();
            var latestStart = long.MinValue;
            foreach (var (chunk, entry) in _loader.ChunksOf(entity, column))
            {
                if (!(entry.TimesOn(_timeline) is RrdTimeRange times) || times.First > _time) continue;
                latestStart = Math.Max(latestStart, times.First);
                started.Add((chunk, Math.Min(times.Last, _time)));
            }
            // A chunk has a value at its first time, so chunks that end before the latest start are out.
            return started.Where(chunk => chunk.Newest >= latestStart)
                .OrderByDescending(chunk => chunk.Newest).ThenByDescending(chunk => chunk.Chunk.Offset);
        }

        private void KeepNewest(RrdChunk chunk, string name)
        {
            var column = chunk.Columns.FirstOrDefault(candidate => candidate.Name == name);
            var times = chunk.Timelines.FirstOrDefault(timeline => timeline.Name == _timeline)?.Values;
            if (column == null || (times == null && !chunk.IsStatic)) return;
            for (var row = 0; row < chunk.RowCount; row++)
            {
                if ((times != null && times[row] > _time) || column.Values.IsNull(row)) continue;
                var age = new RrdRowAge(chunk.IsStatic, times == null ? 0 : times[row], chunk.RowIds[row]);
                if (_found == null || age.CompareTo(_found.Age) > 0) _found = new RrdValue(chunk.EntityPath, column, row, age);
            }
        }

        internal static bool IsRecursive(IArrowArray clear)
            => clear is BooleanArray flags && flags.Length > 0 && flags.GetValue(0) == true;

        /// <summary>Returns the path above, or null for the root. A slash that belongs to a name follows a backslash.</summary>
        internal static string? ParentOf(string path)
        {
            if (path == "/") return null;
            for (var i = path.Length - 1; i > 0; i--)
            {
                if (path[i] != '/') continue;
                var backslashes = 0;
                while (path[i - 1 - backslashes] == '\\') backslashes++;
                if (backslashes % 2 == 0) return path.Substring(0, i);
            }
            return "/";
        }
    }
}
