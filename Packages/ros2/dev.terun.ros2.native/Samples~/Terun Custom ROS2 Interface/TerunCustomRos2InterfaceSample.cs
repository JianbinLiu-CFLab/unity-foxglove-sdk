// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Sample
// Purpose: Source-only custom Terun DTO native ROS2 interface sample.

using System;
using System.Collections.Generic;
using Terun;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

// IMPORTANT: The following DTO names are the static interface identity locked
// by dev.terun.ros2.interfaces v1. Do not rename their
// namespace, type names, or public members without intentionally revising the
// static interface package and rebuilding its distro-specific typesupport add-on.
namespace Terun.Samples
{
    [Serializable]
    public enum SampleStateKind : ushort
    {
        Unknown = 0,
        Active = 1,
    }

    [Serializable]
    public sealed class SampleNestedState
    {
        public bool Enabled { get; set; }
        public string Label { get; set; }
    }

    [Serializable]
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
}

namespace Unity2Foxglove.Ros2ForUnity.Samples
{
    using Terun.Samples;

    /// <summary>
    /// Demonstrates the three custom DTO contract directions. The
    /// generated binding chooses the selected static typesupport add-on; this
    /// sample neither creates a ROS2 node nor retains a ROS2 message object.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Foxglove/ROS2 For Unity/Terun Custom ROS2 Interface")]
    public sealed partial class TerunCustomRos2InterfaceSample : MonoBehaviour
    {
        public const string NativePublishTopic = "/terun/custom/publish";
        public const string NativeSubscribeTopic = "/terun/custom/subscribe";
        public const string NativeBidirectionalTopic = "/terun/custom/bidirectional";
        private const string NativeTransportId = "unity2foxglove.r2fu";

        [Header("Custom DTO Native ROS2 Contracts")]
        [Tooltip("Unity publishes this custom DTO through the selected native ROS2 typesupport add-on.")]
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        [Terun(
            NativePublishTopic,
            Mode = TerunFlow.Publish,
            PublishTransportIds = new[]
            {
                NativeTransportId
            })]
#endif
        [SerializeField] private SampleCustomState _nativePublish = CreateState("publish-only", 1);

        [Tooltip("The selected native ROS2 runtime applies this custom DTO on Unity's main thread.")]
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        [Terun(
            NativeSubscribeTopic,
            Mode = TerunFlow.Subscribe,
            SubscribeTransportId =
                NativeTransportId)]
#endif
        [SerializeField] private SampleCustomState _inputPort;

        /// <summary>
        /// Gets the latest custom DTO applied through the native Subscribe input port.
        /// Keeping this observable makes the sample's ownership boundary explicit.
        /// </summary>
        public SampleCustomState NativeInputPort => _inputPort;

        [Tooltip("Native ROS2 is the inbound source while Foxglove is the explicit JSON output target.")]
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        [Terun(
            NativeBidirectionalTopic,
            Mode = TerunFlow.PublishAndSubscribe,
            Encoding = TerunEncoding.JSON,
            SubscribeTransportId =
                NativeTransportId,
            PublishTransportIds = new[]
            {
                FoxgloveWebSocketTransport.Id
            })]
#endif
        [SerializeField] private SampleCustomState _nativeInputWebSocketOutput = CreateState("bidirectional", 2);

        private void Reset()
        {
            _nativePublish = CreateState("publish-only", 1);
            _inputPort = null;
            _nativeInputWebSocketOutput = CreateState("bidirectional", 2);
        }

        private static SampleCustomState CreateState(string label, int count)
            => new SampleCustomState
            {
                Count = count,
                Kind = SampleStateKind.Active,
                Message = label,
                Bytes = new byte[] { 0x18, 0x1, 0x81 },
                Values = new List<long> { count, count + 1L, count + 2L },
                Nested = new SampleNestedState { Enabled = true, Label = label },
                OptionalCount = count,
                OptionalText = label,
            };
    }
}
