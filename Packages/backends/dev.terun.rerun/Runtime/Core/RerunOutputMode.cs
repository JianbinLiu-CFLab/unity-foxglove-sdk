// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Core
// Purpose: Defines core Rerun runtime concepts shared by encoding, transport, and Unity layers.

using System;

namespace Unity.RerunSDK.Core
{
    /// <summary>
    /// Enumerates supported Rerun Output Mode values.
    /// </summary>
    public enum RerunOutputMode
    {
        FileOnly = 0,
        LiveOnly = 1,
        FileAndLive = 2,
    }

    /// <summary>Some outputs of a running session.</summary>
    [Flags]
    internal enum RerunOutputs
    {
        None = 0,
        File = 1,
        Live = 2,
        All = File | Live
    }
}
