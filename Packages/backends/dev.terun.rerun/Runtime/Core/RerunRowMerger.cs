// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Collects small rows for a short time, so that the file stores them as one chunk.

#nullable enable

using System;
using System.Collections.Generic;
using System.Text;
using Unity.RerunSDK.Encoding;

namespace Unity.RerunSDK.Core
{
    /// <summary>Collects rows with the same entity, columns and timelines. Not thread-safe.</summary>
    internal sealed class RerunRowMerger
    {
        internal const long MaximumGroupBytes = 2 * 1024 * 1024;

        private readonly Action<IReadOnlyList<RerunRow>> _write;
        private readonly long _delayMilliseconds;
        private readonly Dictionary<string, Group> _open = new(StringComparer.Ordinal);
        private readonly Queue<Group> _oldestFirst = new();

        internal RerunRowMerger(Action<IReadOnlyList<RerunRow>> write, long delayMilliseconds)
        {
            _write = write;
            _delayMilliseconds = delayMilliseconds;
        }

        internal void Add(RerunRow row, long nowMilliseconds)
        {
            var key = KeyOf(row);
            if (!_open.TryGetValue(key, out var group))
            {
                group = new Group(key, nowMilliseconds);
                _open.Add(key, group);
                _oldestFirst.Enqueue(group);
            }
            group.Rows!.Add(row);
            group.Bytes += row.Bytes;
            if (group.Bytes >= MaximumGroupBytes) Write(group);
        }

        /// <summary>Writes the groups whose first row has waited long enough.</summary>
        internal void WriteDue(long nowMilliseconds)
        {
            while (_oldestFirst.Count > 0)
            {
                var oldest = _oldestFirst.Peek();
                if (!oldest.IsWritten && nowMilliseconds - oldest.Since < _delayMilliseconds) return;
                _oldestFirst.Dequeue();
                if (!oldest.IsWritten) Write(oldest);
            }
        }

        internal void WriteAll()
        {
            while (_oldestFirst.Count > 0)
            {
                var oldest = _oldestFirst.Dequeue();
                if (!oldest.IsWritten) Write(oldest);
            }
        }

        /// <summary>Forgets all rows without writing them.</summary>
        internal void Clear()
        {
            _open.Clear();
            _oldestFirst.Clear();
        }

        private void Write(Group group)
        {
            _open.Remove(group.Key);
            // The group stays in the queue for a while, but its rows can be large.
            if (group.Rows is not { } rows) return;
            group.Rows = null;
            _write(rows);
        }

        private static string KeyOf(RerunRow row)
        {
            var key = new StringBuilder();
            AppendTo(key, row.EntityPath);
            foreach (var timeline in row.Timelines) AppendTo(key.Append((int)timeline.Kind).Append(' '), timeline.Name);
            foreach (var field in row.Columns.Schema.FieldsList) AppendTo(key, field.Name);
            return key.ToString();
        }

        /// Names can contain every character, so the length tells where a name ends.
        private static void AppendTo(StringBuilder key, string name) => key.Append(name.Length).Append(' ').Append(name);

        private sealed class Group
        {
            internal Group(string key, long since)
            {
                Key = key;
                Since = since;
            }

            internal string Key { get; }
            internal long Since { get; }
            internal List<RerunRow>? Rows { get; set; } = new();
            internal long Bytes { get; set; }
            internal bool IsWritten => Rows == null;
        }
    }
}
