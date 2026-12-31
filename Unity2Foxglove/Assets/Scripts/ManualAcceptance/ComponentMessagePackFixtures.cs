// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: ManualAcceptance/Phase189
// Purpose: Deterministic scalar and nested generated Component MessagePack fixtures.

using Unity.FoxgloveSDK.Components;
using Unity.FoxgloveSDK.Protocol;

namespace Unity2Foxglove.ManualAcceptance
{
    [FoxgloveSchema("phase189.component.Scalar")]
    public sealed class ComponentMsgPackScalarMessage
    {
        public int Value;
        public string Label;
    }

    public sealed class ComponentMsgPackNestedValue
    {
        public bool Enabled;
        public string Label;
    }

    [FoxgloveSchema("phase189.component.Nested")]
    public sealed class ComponentMsgPackNestedMessage
    {
        public int Sequence;
        public ComponentMsgPackNestedValue Nested;
    }

}
