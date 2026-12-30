// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Names the states of a replay.

namespace Unity.RerunSDK.Core
{
    /// <summary>What the replay of a RerunManager is doing.</summary>
    public enum RerunReplayState
    {
        Off,

        /// <summary>The file is being opened in the background.</summary>
        Opening,

        Paused,
        Playing,

        /// <summary>The file could not be opened or read. RerunManager.ReplayError says why.</summary>
        Failed,
    }
}
