// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Project-owned deterministic input for static ROS2 interface tests.

using System.Collections.Generic;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2ForUnity.Native;

namespace Terun.Samples
{
    public sealed partial class CustomInterfaceSampleFixture
    {
        [Terun(
            "/terun/sample_custom_state",
            Mode = TerunFlow.PublishAndSubscribe,
            Encoding = TerunEncoding.JSON,
            SubscribeTransportId =
                TerunRos2TransportProvider.IdValue,
            PublishTransportIds = new[]
            {
                FoxgloveWebSocketTransport.Id
            },
            Reliability = TerunDeliveryReliability.Reliable)]
        public SampleCustomState State { get; set; }
    }

    public enum SampleStateKind : ushort
    {
        Unknown = 0,
        Active = 1
    }

    public sealed class SampleNestedState
    {
        public bool Enabled { get; set; }
        public string Label { get; set; }
    }

    public sealed class SampleCustomState
    {
        public int Count { get; set; }
        public SampleStateKind Kind { get; set; }
        public string Message { get; set; }
        public byte[] Bytes { get; set; }
        public List<long> Values { get; set; }
        public SampleNestedState Nested { get; set; }
        public int? OptionalCount { get; set; }
        public string OptionalText { get; set; }
    }

    /// <summary>Deliberately wire-distinct fixture used to prove revision gating.</summary>
    public sealed class SampleCustomStateV2
    {
        public int Count { get; set; }
        public double Velocity { get; set; }
    }

    public sealed class Phase184NestedSequenceItem
    {
        public string Label { get; set; }
    }

    public sealed class Phase184NestedSequenceState
    {
        public List<Phase184NestedSequenceItem> Children { get; set; }
    }
}

