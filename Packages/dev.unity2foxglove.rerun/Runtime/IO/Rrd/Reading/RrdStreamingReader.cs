// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Rrd/Reading
// Purpose: Reads the chunks of a recording from start to end. It needs no index.

#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using Rerun.Common.V1Alpha1;

namespace Unity.RerunSDK.IO.Rrd
{
    /// <summary>
    /// Reads the first recording of a file, also when the file was cut. Blueprints and other recordings are skipped.
    /// </summary>
    internal sealed class RrdStreamingReader : IDisposable
    {
        private readonly RrdMessageReader _messages;
        private readonly List<string> _warnings = new List<string>();
        private readonly HashSet<string> _others = new HashSet<string>(StringComparer.Ordinal);
        private StoreId? _recording;

        /// <summary>Takes over the stream, which must support seeking.</summary>
        internal RrdStreamingReader(Stream file, RrdReadOptions? options = null)
            : this(new RrdMessageReader(file, options))
        {
        }

        internal RrdStreamingReader(RrdMessageReader messages) => _messages = messages;

        /// <summary>The file ended inside a message. The chunks before it are complete.</summary>
        internal bool IsTruncated => _messages.IsTruncated;

        internal IReadOnlyList<string> Warnings => _warnings;

        public void Dispose() => _messages.Dispose();

        internal bool TryRead(out RrdChunk chunk) => TryRead(out chunk, out _);

        internal bool TryRead(out RrdChunk chunk, out RrdMessagePlace place)
        {
            while (_messages.TryFindNext(out place))
            {
                if (place.Kind != RrdConstants.MsgKindArrowMsg) continue;
                var message = _messages.ReadArrowMessage(place.Offset, place.Size);
                if (!IsSelected(message.StoreId)) continue;
                chunk = _messages.DecodeChunk(message, place.Offset);
                return true;
            }
            chunk = null!;
            return false;
        }

        private bool IsSelected(StoreId store)
        {
            if (store.Kind != StoreKind.Recording) return false;
            _recording ??= store;
            if (store.Equals(_recording)) return true;
            if (_others.Add(store.RecordingId)) _warnings.Add(WarningForOther(store.RecordingId));
            return false;
        }

        internal static string WarningForOther(string recordingId)
            => $"The file also contains recording '{recordingId}'. Only the first recording is read.";
    }
}
