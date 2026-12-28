// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Registrar and hosted binding implementations.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    internal sealed partial class TerunRos2CustomPublisherHub
    {
        private sealed class CollectingRegistrar : ITerunRos2CustomPublisherRegistrar
        {
            private readonly TerunRos2CustomPublisherHub _hub;
            private readonly MonoBehaviour _source;
            private readonly TerunTopicBus _bus;
            private readonly TerunResolvedQos _inheritedQos;
            private readonly TerunRos2RouteEndpoint _defaultSource;
            private readonly TerunRos2RouteEndpoint _defaultTargets;

            internal CollectingRegistrar(
                TerunRos2CustomPublisherHub hub,
                MonoBehaviour source,
                TerunTopicBus bus,
                TerunResolvedQos inheritedQos,
                TerunRos2RouteEndpoint defaultSource,
                TerunRos2RouteEndpoint defaultTargets)
            {
                _hub = hub;
                _source = source;
                _bus = bus;
                _inheritedQos = inheritedQos;
                _defaultSource = defaultSource;
                _defaultTargets = defaultTargets;
            }

            public void Register<TDto, TEnvelope>(
                TerunRos2CustomPublisherContract contract,
                Func<TDto, string, ulong, ulong, TerunRos2CustomOutboundMappingContext, TEnvelope> map,
                Action<TEnvelope> dispose)
                where TEnvelope : ROS2.Message, new()
                => _hub.AddBinding(
                    _source,
                    _bus,
                    _inheritedQos,
                    _defaultSource,
                    _defaultTargets,
                    contract,
                    map,
                    dispose);
        }

        internal sealed class HostedBinding<TDto, TEnvelope> : ITerunRos2CustomPublisherHostedBinding
            where TEnvelope : ROS2.Message, new()
        {
            private readonly TerunRos2CustomPublisherBinding<TDto, TEnvelope> _binding;

            internal HostedBinding(
                string identity,
                int sourceInstanceId,
                TerunRos2CustomPublisherBinding<TDto, TEnvelope> binding)
            {
                Identity = identity;
                SourceInstanceId = sourceInstanceId;
                _binding = binding;
            }

            public string Identity { get; }
            public int SourceInstanceId { get; }
            public string Topic => _binding.Topic;
            public bool IsStopped => _binding.IsStopped;
            public bool CleanupPending => _binding.CleanupPending;
            public bool CleanupRetryExhausted => _binding.CleanupRetryExhausted;
            public bool CleanupRetryFatal => _binding.CleanupRetryFatal;
            public void Stop() => _binding.Stop();
            public bool TryRetryCleanup() => _binding.TryRetryCleanup();
            public bool TryForceRetryCleanup() => _binding.TryForceRetryCleanup();

            public TerunTransportPublishResult PublishGenerated(
                ITerunGeneratedMemberAccess member,
                ulong logTimeNs)
            {
                if (!(member is TerunGeneratedMemberAccess<TDto> typed))
                {
                    return TerunTransportPublishResult.Rejected(
                        "The generated member type does not match the R2FU custom publisher DTO.");
                }

                return _binding.TryPublishCaptured(typed.Read(), logTimeNs)
                    ? TerunTransportPublishResult.Accepted()
                    : TerunTransportPublishResult.Failed(
                        "The R2FU custom publisher did not publish the captured DTO.");
            }
        }
    }
}
#endif
