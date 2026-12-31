// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core/Runtime
// Purpose: FoxgloveRuntime RecordingAndReplay responsibilities.

using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Unity.FoxgloveSDK.IO;
using Unity.FoxgloveSDK.Protocol;
using Unity.FoxgloveSDK.Schemas;
using Unity.FoxgloveSDK.Transport;
using static Unity.FoxgloveSDK.Transport.TransportStatsSnapshot;

namespace Unity.FoxgloveSDK.Core
{
    public partial class FoxgloveRuntime
    {
        // ── Assets ──

        /// <summary>Register a local file system root for fetchAsset under the given URI prefix.</summary>
        public void RegisterAssetRoot(string uriPrefix, string localRoot, long maxBytes = 16 * 1024 * 1024)
        {
            ThrowIfSessionCleanupPending();
            _assets.RegisterRoot(uriPrefix, localRoot, maxBytes);
        }

        /// <summary>Asset registry for fetchAsset capability.</summary>
        public FoxgloveAssetRegistry Assets => _assets;

        // ── Recording (delegated) ──

        /// <summary>Whether recording is enabled.</summary>
        public bool RecordingEnabled => _recording.IsEnabled;

        /// <summary>Enable MCAP recording for the next session start.</summary>
        public void EnableRecording(string filePath, int chunkSizeBytes = McapRecorder.DefaultChunkSizeBytes, string compression = "", string coordinateMode = "")
        {
            ThrowIfSessionCleanupPending();
            _recording.Enable(filePath, chunkSizeBytes, compression, coordinateMode);
        }

        /// <summary>Enable MCAP recording with explicit output and input coordinate conventions.</summary>
        public void EnableRecording(
            string filePath,
            int chunkSizeBytes,
            string compression,
            string outputCoordinateMode,
            string inputCoordinateMode)
        {
            ThrowIfSessionCleanupPending();
            _recording.Enable(
                filePath,
                chunkSizeBytes,
                compression,
                outputCoordinateMode,
                inputCoordinateMode);
        }

        /// <summary>Enable MCAP recording with advanced writer options for the next session start.</summary>
        public void EnableRecording(string filePath, McapWriterOptions options, string coordinateMode = "")
        {
            ThrowIfSessionCleanupPending();
            _recording.Enable(filePath, options, coordinateMode);
        }

        /// <summary>Enable MCAP recording with paired coordinate conventions.</summary>
        public void EnableRecording(
            string filePath,
            McapWriterOptions options,
            string outputCoordinateMode,
            string inputCoordinateMode)
        {
            ThrowIfSessionCleanupPending();
            _recording.Enable(filePath, options, outputCoordinateMode, inputCoordinateMode);
        }

        /// <summary>Set the coordinate mode on the recording controller.</summary>
        public void SetRecordingCoordinateMode(string mode)
        {
            ThrowIfSessionCleanupPending();
            _recording.SetCoordinateMode(mode);
        }
        /// <summary>Set paired coordinate conventions on the recording controller.</summary>
        public void SetRecordingCoordinateModes(string outputMode, string inputMode)
        {
            ThrowIfSessionCleanupPending();
            _recording.SetCoordinateModes(outputMode, inputMode);
        }
        /// <summary>Disable recording.</summary>
        public void DisableRecording() => _recording.Disable();

    }
}
