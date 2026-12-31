// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using Unity.FoxgloveSDK.Components;

namespace Unity2Foxglove.ManualAcceptance
{
    /// <summary>Typed nested publisher used by the Phase189 maintained scene.</summary>
    public sealed class ComponentMsgPackNestedPublisher : FoxglovePublisher<ComponentMsgPackNestedMessage>
    {
        public string AcceptanceTopic => Topic;
        public PublisherEncodingOverride AcceptanceEncoding => EncodingOverride;

        public void SetAcceptanceContract(string topic, PublisherEncodingOverride encoding)
        {
            _topic = topic ?? string.Empty;
            _encodingOverride = encoding;
        }

        protected override ComponentMsgPackNestedMessage CreateMessage()
            => new ComponentMsgPackNestedMessage
            {
                Sequence = 189,
                Nested = new ComponentMsgPackNestedValue { Enabled = true, Label = "phase189-nested" }
            };
    }
}
