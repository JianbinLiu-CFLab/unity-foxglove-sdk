// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Recording
// Purpose: High-level MCAP recorder that wraps McapWriter. Handles chunk
// management, schema/channel deduplication, metadata indexes, compression,
// and final summary/statistics output on close. Attaches to FoxgloveSession
// via dual-write hooks so live publish data is simultaneously recorded.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Util;
using ZstdSharp;

namespace Unity.FoxgloveSDK.IO
{
    public partial class McapRecorder
    {
        private void WriteRecoverableTrailerAfterDroppedChunk()
        {
            _writer.WriteDataEnd(0);
            McapSummarySerializer.WriteSummaryAndFooter(
                _writer,
                BuildFinalSummary(includeStatistics: false),
                _options.UseSummaryOffsets,
                _options.EnableCrcs);
            _writer.WriteMagic();
            _writer.Flush();
        }

        private bool TryRecoverAfterFailedChunkFlush(long flushStartPosition, Exception flushError)
        {
            if (!_writer.CanSeek)
                return false;

            try
            {
                _writer.TruncateToPosition(flushStartPosition);

                _log.LogWarning(
                    $"MCAP recorder dropped an incomplete chunk; writing a recoverable indexed trailer without final statistics: {flushError.Message}");
                WriteRecoverableTrailerAfterDroppedChunk();
                return true;
            }
            catch (Exception recoveryError)
            {
                _log.LogWarning(
                    $"MCAP recorder could not recover after a failed final chunk flush; file may be incomplete: {recoveryError.Message}");
                return false;
            }
        }

    }
}
