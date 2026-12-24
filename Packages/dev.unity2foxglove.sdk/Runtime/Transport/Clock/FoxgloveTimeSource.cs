// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Transport/Clock
// Purpose: Time source options of FoxgloveManager.

namespace Unity.FoxgloveSDK.Transport
{
    /// <summary>
    /// Clock that FoxgloveManager uses for timestamps and publish cadence.
    /// </summary>
    public enum FoxgloveTimeSource
    {
        /// <summary>System time. Use it when Unity works with real devices.</summary>
        System = 0,

        /// <summary>
        /// Unity game time. It stops when the game is paused and follows
        /// <c>Time.timeScale</c>. Use it when Unity is the simulator.
        /// </summary>
        Simulation = 1
    }
}
