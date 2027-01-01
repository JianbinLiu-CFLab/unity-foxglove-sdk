// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Extracted from TerunRos2SubscriptionHub.cs (TerunRos2DiscoveryKey, TerunRos2SourceDiscovery, TerunRos2ContractActivationDisposition, TerunRos2ContractActivation).

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections.Concurrent;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity.Profiling;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    internal readonly struct TerunRos2DiscoveryKey : IComparable<TerunRos2DiscoveryKey>
    {
        internal TerunRos2DiscoveryKey(
            string sourceType,
            int sourceInstanceId,
            string topic,
            string member)
        {
            SourceType = sourceType ?? string.Empty;
            SourceInstanceId = sourceInstanceId;
            Topic = topic ?? string.Empty;
            Member = member ?? string.Empty;
        }

        internal string SourceType { get; }
        internal int SourceInstanceId { get; }
        internal string Topic { get; }
        internal string Member { get; }

        public int CompareTo(TerunRos2DiscoveryKey other)
        {
            var order = string.CompareOrdinal(SourceType, other.SourceType);
            if (order != 0)
                return order;
            order = SourceInstanceId.CompareTo(other.SourceInstanceId);
            if (order != 0)
                return order;
            order = string.CompareOrdinal(Topic, other.Topic);
            return order != 0 ? order : string.CompareOrdinal(Member, other.Member);
        }

        public override string ToString()
            => SourceType + "|" + SourceInstanceId + "|" + Topic + "|" + Member;
    }

    internal static class TerunRos2SourceDiscovery
    {
        internal static bool TryGet(
            MonoBehaviour behaviour,
            out ITerunRos2SubscriptionSource source)
        {
            source = behaviour as ITerunRos2SubscriptionSource;
            return behaviour != null && behaviour.isActiveAndEnabled && source != null;
        }

        internal static bool TryGetCustom(
            MonoBehaviour behaviour,
            out ITerunRos2CustomSubscriptionSource source)
        {
            source = behaviour as ITerunRos2CustomSubscriptionSource;
            return behaviour != null && behaviour.isActiveAndEnabled && source != null;
        }
    }

    internal enum TerunRos2ContractActivationDisposition
    {
        Rejected = 0,
        NotApplicable = 1,
        Active = 2
    }

    internal static class TerunRos2ContractActivation
    {
        internal static bool TryResolve(
            TerunRos2GeneratedContract contract,
            TerunSubscriptionSessionPolicy policy,
            out TerunResolvedQos qos,
            out string diagnostic)
            => Resolve(
                   contract,
                   policy,
                   TerunResolvedQos.Default,
                   out qos,
                   out _,
                   out diagnostic)
               == TerunRos2ContractActivationDisposition.Active;

        internal static bool TryResolve(
            TerunRos2GeneratedContract contract,
            TerunSubscriptionSessionPolicy policy,
            out TerunResolvedQos qos,
            out TerunRos2RegistrationError error,
            out string diagnostic)
            => Resolve(
                   contract,
                   policy,
                   TerunResolvedQos.Default,
                   out qos,
                   out error,
                   out diagnostic)
               == TerunRos2ContractActivationDisposition.Active;

        internal static TerunRos2ContractActivationDisposition Resolve(
            TerunRos2GeneratedContract contract,
            TerunSubscriptionSessionPolicy policy,
            TerunResolvedQos inheritedQos,
            out TerunResolvedQos qos,
            out TerunRos2RegistrationError error,
            out string diagnostic)
        {
            qos = TerunResolvedQos.Default;
            error = TerunRos2RegistrationError.RegistrationRejected;
            if (contract == null)
            {
                diagnostic = "Generated ROS2 contract is missing.";
                return TerunRos2ContractActivationDisposition.Rejected;
            }
            if (!contract.HasCompleteMetadata)
            {
                diagnostic = "Generated ROS2 contract does not carry complete native metadata.";
                return TerunRos2ContractActivationDisposition.Rejected;
            }
            if (contract.ContractKind == TerunRos2GeneratedContractKind.CustomInterface
                && !contract.HasCompleteCustomMetadata)
            {
                diagnostic = "Generated custom ROS2 contract does not carry complete interface metadata.";
                return TerunRos2ContractActivationDisposition.Rejected;
            }
            if (policy == null || !policy.SubscriptionsEnabled)
            {
                diagnostic = "Terun subscriptions are disabled for the captured session.";
                return TerunRos2ContractActivationDisposition.Rejected;
            }
            if (contract.Source != 0
                && !Enum.IsDefined(
                    typeof(TerunRos2RouteEndpoint),
                    contract.Source))
            {
                diagnostic = "Generated ROS2 contract has an invalid Source declaration.";
                return TerunRos2ContractActivationDisposition.Rejected;
            }
            if (!Enum.IsDefined(typeof(TerunFlow), contract.Mode))
            {
                diagnostic = "Generated ROS2 contract has an invalid mode declaration.";
                return TerunRos2ContractActivationDisposition.Rejected;
            }
            if (!Enum.IsDefined(typeof(TerunPolicy), contract.Policy)
                || float.IsNaN(contract.Hz)
                || float.IsInfinity(contract.Hz)
                || contract.Hz < 0f
                || float.IsNaN(contract.HeartbeatIntervalSeconds)
                || float.IsInfinity(contract.HeartbeatIntervalSeconds)
                || contract.HeartbeatIntervalSeconds < 0f
                || (contract.HasExplicitHz && contract.Hz <= 0f)
                || (contract.Policy == TerunPolicy.Trigger && contract.HasExplicitHz))
            {
                diagnostic = "Generated ROS2 contract has invalid update-policy metadata.";
                return TerunRos2ContractActivationDisposition.Rejected;
            }
            var permitsNativePublishAndSubscribe =
                contract.Mode == TerunFlow.PublishAndSubscribe
                && (contract.ContractKind == TerunRos2GeneratedContractKind.PackagedMessage
                    || contract.HasCompleteCustomMetadata);
            if (contract.Mode != TerunFlow.Subscribe
                && !permitsNativePublishAndSubscribe)
            {
                diagnostic = "Native ROS2 subscriptions require Subscribe mode.";
                return TerunRos2ContractActivationDisposition.Rejected;
            }

            var topology = TerunRos2RouteResolver.Resolve(
                contract.Mode,
                contract.Source,
                hasExplicitSource: contract.Source != 0,
                declaredTargets: 0,
                hasExplicitTargets: false,
                defaultSource:
                    TerunRos2RouteResolver
                        .FromSubscribeProvider(
                            policy.DefaultProvider),
                defaultTargets:
                    TerunRos2RouteEndpoint.WebSocket,
                hasExplicitWebSocketEncoding:
                    contract.DeclaredSubscriptionEncoding
                    != 0);
            if (!topology.Success)
            {
                error = TerunRos2RegistrationError.RegistrationRejected;
                diagnostic = topology.DiagnosticMessage;
                return TerunRos2ContractActivationDisposition.Rejected;
            }
            if (topology.Route.Source
                != TerunRos2RouteEndpoint.R2fu)
            {
                error = TerunRos2RegistrationError.None;
                diagnostic = "The captured provider is not native ROS2.";
                return TerunRos2ContractActivationDisposition.NotApplicable;
            }
            if (!contract.SupportsRos2Native)
            {
                error = TerunRos2RegistrationError.UnsupportedMessageType;
                diagnostic = "The generated input type has no native ROS2 capability.";
                return TerunRos2ContractActivationDisposition.Rejected;
            }

            var qosResolution =
                contract.ResolveQos(inheritedQos);
            if (!qosResolution.Success)
            {
                error = TerunRos2RegistrationError.UnsupportedQos;
                diagnostic = qosResolution.DiagnosticMessage;
                return TerunRos2ContractActivationDisposition.Rejected;
            }

            qos = qosResolution.Qos;
            error = TerunRos2RegistrationError.None;
            diagnostic = string.Empty;
            return TerunRos2ContractActivationDisposition.Active;
        }

    }
}
#endif
