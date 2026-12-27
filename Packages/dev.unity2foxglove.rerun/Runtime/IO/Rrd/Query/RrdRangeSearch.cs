// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd/Query
// Purpose: Finds the rows of a time range.

#nullable enable

using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>Returns rows sorted by time and row ID, although the chunks of a recording may overlap.</summary>
    internal sealed class RrdRangeSearch
    {
        private readonly RrdDataLoader _loader;
        private readonly long _first;
        private readonly long _last;
        private readonly string _timeline;
        private readonly IReadOnlyCollection<string>? _columns;

        internal RrdRangeSearch(RrdDataLoader loader, long first, long last, string timeline, IReadOnlyCollection<string>? columns)
        {
            _loader = loader;
            _first = first;
            _last = last;
            _timeline = timeline;
            _columns = columns;
        }

        internal IEnumerable<RrdQueryStep<RrdRow>> Steps(IEnumerable<string> entities)
        {
            if (_first > _last) yield break;
            var chunks = entities.SelectMany(ChunksOf).OrderBy(chunk => chunk.First).ThenBy(chunk => chunk.Entry.Offset).ToList();
            var next = 0;
            // Rows of the chunks that were read. The oldest one is the next result as soon as no unread chunk can have an older one.
            var rows = new SortedSet<(RrdRowAge Age, int Chunk, int Row)>();
            var open = new Dictionary<int, (RrdChunk Chunk, List<RrdDataColumn> Columns, int Rows)>();
            var openBytes = 0L;
            while (true)
            {
                while (next < chunks.Count && (rows.Count == 0 || chunks[next].First <= rows.Min.Age.Time))
                {
                    yield return RrdQueryStep<RrdRow>.Read(chunks[next].Entry.Size);
                    var chunk = _loader.Read(chunks[next].Entry);
                    var columns = ColumnsOf(chunk, chunks[next].Columns);
                    var found = RowsOf(chunk, columns, next).ToList();
                    rows.UnionWith(found);
                    if (found.Count > 0)
                    {
                        openBytes += chunk.Bytes;
                        if (open.Count > 0 && openBytes > _loader.MaximumOpenBytes)
                            throw new RrdLimitException($"{open.Count + 1} chunks with overlapping times need {openBytes} bytes at once, more "
                                + $"than the limit of {_loader.MaximumOpenBytes}. Ask for a shorter time, fewer entities or fewer columns.");
                        open[next] = (chunk, columns, found.Count);
                    }
                    next++;
                }
                if (rows.Count == 0) yield break;

                var (age, index, row) = rows.Min;
                rows.Remove(rows.Min);
                var source = open[index];
                if (source.Rows == 1)
                {
                    open.Remove(index);
                    openBytes -= source.Chunk.Bytes;
                }
                else open[index] = (source.Chunk, source.Columns, source.Rows - 1);
                var changed = source.Columns.Where(column => !column.Values.IsNull(row)).ToList();
                yield return RrdQueryStep<RrdRow>.Found(new RrdRow(source.Chunk, row, age.Time, changed),
                    changed.Sum(column => RrdValues.BytesOf(column, row)));
            }
        }

        /// <summary>Returns the chunks with values in the range. Static values hide the timed values of their column.</summary>
        private IEnumerable<(RrdChunkEntry Entry, List<string> Columns, long First)> ChunksOf(string entity)
        {
            var chunks = _loader.ChunksOf(entity);
            var hidden = new HashSet<string>(chunks.SelectMany(chunk => chunk.Columns).Where(column => column.IsStatic).Select(column => column.Name));
            foreach (var chunk in chunks)
            {
                var columns = chunk.Columns.Where(column => (_columns == null || _columns.Contains(column.Name)) && !hidden.Contains(column.Name))
                    .Select(column => (column.Name, Times: column.TimesOn(_timeline)))
                    .Where(column => column.Times?.First <= _last && column.Times?.Last >= _first).ToList();
                if (columns.Count > 0)
                    yield return (chunk, columns.Select(column => column.Name).ToList(), columns.Min(column => column.Times!.Value.First));
            }
        }

        private List<RrdDataColumn> ColumnsOf(RrdChunk chunk, List<string> names)
        {
            // Every name is looked up, because a missing column is an error behind an unsupported one too.
            var unsupported = names.Where(name => RrdDataLoader.ColumnOf(chunk, name) == null).ToList();
            if (_columns != null && unsupported.Count > 0) throw RrdDataLoader.UnsupportedColumn(chunk, unsupported[0]);
            return chunk.Columns.Where(column => names.Contains(column.Name)).ToList();
        }

        private IEnumerable<(RrdRowAge, int, int)> RowsOf(RrdChunk chunk, List<RrdDataColumn> columns, int index)
        {
            var times = RrdDataLoader.TimesOf(chunk, _timeline);
            for (var row = 0; row < chunk.RowCount; row++)
            {
                if (times[row] >= _first && times[row] <= _last && columns.Any(column => !column.Values.IsNull(row)))
                    yield return (new RrdRowAge(false, times[row], chunk.RowIds[row]), index, row);
            }
        }
    }
}
