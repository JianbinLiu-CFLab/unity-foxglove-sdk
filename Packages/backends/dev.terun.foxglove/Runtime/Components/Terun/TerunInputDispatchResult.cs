// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Terun
// Purpose: Extracted from TerunInputRouter.cs (TerunInputDispatchStatus, TerunInputDispatchResult).

using System;
using Terun;
using Unity.FoxgloveSDK.Schemas.MsgPack;

namespace Unity.FoxgloveSDK.Components
{
    public enum TerunInputDispatchStatus
    {
        Staged,
        UnknownTopic,
        PayloadTooLarge,
        RateLimited,
        DecodeRejected
    }

    public readonly struct TerunInputDispatchResult
    {
        public TerunInputDispatchResult(TerunInputDispatchStatus status, string diagnostic, int stagedCount)
        {
            Status = status;
            Diagnostic = diagnostic ?? string.Empty;
            StagedCount = stagedCount;
        }

        public TerunInputDispatchStatus Status { get; }
        public string Diagnostic { get; }
        /// <summary>Number of generated inputs that accepted and staged this payload.</summary>
        public int StagedCount { get; }
    }
}
