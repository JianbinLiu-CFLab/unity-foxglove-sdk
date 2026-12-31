// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Extracted from TerunSchemaMcapMetadata.cs (TerunReplaySchemaGuardState, TerunReplaySchemaGuardResult).

using System;
using Newtonsoft.Json;
using Unity.FoxgloveSDK.Core;
using Unity.FoxgloveSDK.IO;

namespace Unity.FoxgloveSDK.Components
{
    /// <summary>Replay guard result states for Terun schema metadata stored in MCAP files.</summary>
    public enum TerunReplaySchemaGuardState
    {
        Match,
        MissingRecorded,
        MissingCurrent,
        MalformedRecorded,
        Mismatch,
        Skipped
    }

    /// <summary>
    /// Comparison result for recorded and current Terun schema manifest hashes.
    /// For a mode-aware evaluation, <see cref="IsBlocking"/> is the decision
    /// for the selected schema identity policy.
    /// </summary>
    public sealed class TerunReplaySchemaGuardResult
    {
        public TerunReplaySchemaGuardState State { get; }
        /// <summary>
        /// True when the evaluated contract blocks replay.
        /// </summary>
        public bool IsBlocking { get; }
        public string Message { get; }
        public string RecordedGlobalManifestHash { get; }
        public string CurrentGlobalManifestHash { get; }

        public TerunReplaySchemaGuardResult(
            TerunReplaySchemaGuardState state,
            bool isBlocking,
            string message,
            string recordedGlobalManifestHash,
            string currentGlobalManifestHash)
        {
            State = state;
            IsBlocking = isBlocking;
            Message = message ?? string.Empty;
            RecordedGlobalManifestHash = recordedGlobalManifestHash ?? string.Empty;
            CurrentGlobalManifestHash = currentGlobalManifestHash ?? string.Empty;
        }
    }
}
