// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd
// Purpose: Remembers the chunks of a recording until its footer is written.

#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Unity.RerunSDK.Encoding;
using ArrowSchema = Apache.Arrow.Schema;

namespace Unity.RerunSDK.IO.Rrd
{
    internal sealed partial class RrdFooterBuilder
    {
        /// <summary>The chunks of one recording in the order of the file.</summary>
        private sealed class Store
        {
            private readonly Dictionary<string, ChunkLayout> _layouts = new(StringComparer.Ordinal);
            private readonly Dictionary<string, string> _entityPaths = new(StringComparer.Ordinal);
            private readonly List<ChunkLayout> _layoutsInOrder = new();
            private readonly List<ChunkEntry> _chunks = new();

            internal Store(string recordingId, string applicationId)
            {
                RecordingId = recordingId;
                ApplicationId = applicationId;
            }

            internal string RecordingId { get; }
            internal string ApplicationId { get; }
            internal IReadOnlyList<ChunkEntry> Chunks => _chunks;
            internal IReadOnlyList<ChunkLayout> Layouts => _layoutsInOrder;

            internal void Add(RrdManifestChunkInfo info, RrdPayloadSpan payloadSpan)
            {
                var key = ChunkLayout.KeyOf(info);
                if (!_layouts.TryGetValue(key, out var layout))
                {
                    layout = new ChunkLayout(info, _layoutsInOrder.Count);
                    _layouts.Add(key, layout);
                    _layoutsInOrder.Add(layout);
                }
                if (!_entityPaths.TryGetValue(info.EntityPath, out var entityPath))
                    _entityPaths.Add(info.EntityPath, entityPath = info.EntityPath);
                _chunks.Add(new ChunkEntry(info, layout, entityPath, payloadSpan));
            }
        }

        /// <summary>The columns that many chunks have in common.</summary>
        private sealed class ChunkLayout
        {
            private readonly IReadOnlyList<RrdManifestComponentInfo> _components;

            internal ChunkLayout(RrdManifestChunkInfo info, int number)
            {
                Number = number;
                IsStatic = info.IsStatic;
                Schema = info.SorbetSchema;
                Timelines = info.Timelines;
                _components = info.Components;
            }

            internal int Number { get; }
            internal bool IsStatic { get; }
            internal ArrowSchema Schema { get; }
            internal IReadOnlyList<RrdManifestTimelineInfo> Timelines { get; }

            internal bool Has(ComponentKey component) => _components.Any(component.Matches);

            /// <summary>Returns -1 without this timeline.</summary>
            internal int PlaceOf(string timeline)
            {
                for (var i = 0; !IsStatic && i < Timelines.Count; i++)
                    if (Timelines[i].Name == timeline) return i;
                return -1;
            }

            internal static string KeyOf(RrdManifestChunkInfo info)
            {
                var key = new StringBuilder(info.IsStatic ? "static " : "");
                foreach (var timeline in info.Timelines) AppendTo(key.Append((int)timeline.Kind).Append(' '), timeline.Name);
                foreach (var component in info.Components)
                {
                    AppendTo(key.Append('|'), component.Archetype);
                    AppendTo(key, component.Component);
                    AppendTo(key, component.ComponentType);
                }
                return key.ToString();
            }

            /// Names can contain every character, so the length tells where a name ends.
            private static void AppendTo(StringBuilder key, string name) => key.Append(name.Length).Append(' ').Append(name);
        }

        /// <summary>What the footer says about one chunk only.</summary>
        private readonly struct ChunkEntry
        {
            /// The first and the last time on every timeline of the layout.
            private readonly long[] _times;

            internal ChunkEntry(RrdManifestChunkInfo info, ChunkLayout layout, string entityPath, RrdPayloadSpan payloadSpan)
            {
                Layout = layout;
                EntityPath = entityPath;
                ChunkId = info.ChunkId;
                RowCount = info.RowCount;
                UncompressedSize = info.UncompressedSize;
                PayloadSpan = payloadSpan;
                _times = new long[info.Timelines.Count * 2];
                for (var i = 0; i < info.Timelines.Count; i++)
                {
                    _times[2 * i] = info.Timelines[i].First;
                    _times[2 * i + 1] = info.Timelines[i].Last;
                }
            }

            internal ChunkLayout Layout { get; }
            internal string EntityPath { get; }
            internal RerunTuid ChunkId { get; }
            internal ulong RowCount { get; }
            internal ulong UncompressedSize { get; }
            internal RrdPayloadSpan PayloadSpan { get; }

            internal long? FirstAt(int timeline) => timeline < 0 ? null : _times[2 * timeline];
            internal long? LastAt(int timeline) => timeline < 0 ? null : _times[2 * timeline + 1];
        }
    }
}
