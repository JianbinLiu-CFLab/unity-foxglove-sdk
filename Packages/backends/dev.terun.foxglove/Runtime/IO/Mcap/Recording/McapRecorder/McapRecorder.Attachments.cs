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
        /// <summary>
        /// Write an attachment outside chunks. Flushes the active chunk first.
        /// Safe no-op if recording failed or already closed.
        /// </summary>
        public void AddAttachment(string name, string mediaType, byte[] data, ulong logTimeNs, ulong createTimeNs = 0)
        {
            lock (_lock)
            {
                if (_recordingFailed || _closed) return;
                FlushChunk();
                var attachmentRecordStart = _writer.Position;
                McapAttachmentIndex index;
                try
                {
                    index = _writer.WriteAttachment(logTimeNs, createTimeNs, name, mediaType, data, _options.EnableCrcs);
                }
                catch (Exception ex)
                {
                    HandleTopLevelRecordWriteFailure(attachmentRecordStart, ex, "Attachment");
                    throw;
                }
                _attachmentIdx.Add(index);
                _attachmentCount++;
            }
        }

    }
}
