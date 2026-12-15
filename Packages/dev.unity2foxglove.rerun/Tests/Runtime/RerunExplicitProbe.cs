// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Packages/dev.unity2foxglove.rerun/Tests/Runtime
// Purpose: Selects only the two declared transports even with another active provider.

using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity.FoxgloveSDK.Rerun.Tests
{
    public sealed partial class RerunExplicitProbe : MonoBehaviour
    {
        public int Reads { get; private set; }

        [FoxRun("/test/explicit", Policy = FoxRunPolicy.Trigger, Encoding = FoxRunEncoding.JSON,
            PublishTransportIds = new[] { FoxgloveWebSocketTransport.Id, "unity2foxglove.rerun" })]
        private int ExplicitValue => ++Reads;
    }
}
