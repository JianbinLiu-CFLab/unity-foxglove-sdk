// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Main-thread custom DTO native-output registration over TerunTopicBus.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using Terun;
using Unity.FoxgloveSDK.Components;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    internal interface ITerunRos2CustomPublisherHostedBinding
    {
        string Identity { get; }
        int SourceInstanceId { get; }
        string Topic { get; }
        bool IsStopped { get; }
        bool CleanupPending { get; }
        bool CleanupRetryExhausted { get; }
        bool CleanupRetryFatal { get; }
        void Stop();
        bool TryRetryCleanup();
        bool TryForceRetryCleanup();
        TerunTransportPublishResult PublishGenerated(
            ITerunGeneratedMemberAccess member,
            ulong logTimeNs);
    }

    /// <summary>
    /// Independent output-demand hub for generated custom DTO publishers.
    /// It owns no node itself: every endpoint lease is acquired from the custom
    /// transport host so input and output converge on one node lifecycle.
    /// </summary>
    [DefaultExecutionOrder(-434)]
    [AddComponentMenu("")]
    internal sealed partial class TerunRos2CustomPublisherHub : MonoBehaviour
    {
        private const float ScanIntervalSeconds = 0.5f;
        private const int MaximumBindings = 4096;

        private readonly List<ITerunRos2CustomPublisherHostedBinding> _bindings =
            new List<ITerunRos2CustomPublisherHostedBinding>();
        private readonly List<ITerunRos2CustomPublisherHostedBinding> _stale =
            new List<ITerunRos2CustomPublisherHostedBinding>();
        private readonly HashSet<string> _existing = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _seen = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _nativeDemand = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _terminalRegistrationFailures =
            new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _warnings = new HashSet<string>(StringComparer.Ordinal);
        private readonly TerunRos2CustomPublisherSessionTracker _publishSessionTracker =
            new TerunRos2CustomPublisherSessionTracker();
        private FoxgloveManager _manager;
        private TerunRos2TransportProvider _provider;
        private float _scanCooldown;
        private float _cleanupRetryCooldown;
        private bool _stopping;
        private bool _providerSessionActive;
        private bool _scanCompleted;

        internal void BindProviderOwner(
            FoxgloveManager manager,
            TerunRos2TransportProvider provider)
        {
            _provider = provider;
            SetManager(manager);
        }

        internal void SetProviderSessionActive(bool active)
        {
            if (_providerSessionActive == active)
                return;
            _providerSessionActive = active;
            if (!active)
                StopBindings();
            _scanCooldown = 0f;
            _cleanupRetryCooldown = 0f;
        }

        /// <summary>
        /// Reports whether a started typed binding exists for the captured
        /// source component and topic. Topics without one are not R2FU output.
        /// </summary>
        internal bool OwnsGeneratedTopic(
            in TerunGeneratedTransportPublishRequest request)
        {
            if (_stopping || !_providerSessionActive)
                return false;
            var source = request.Source as UnityEngine.Object;
            return source != null
                   && FindGeneratedBinding(
                       _bindings,
                       source.GetInstanceID(),
                       request.Topic) != null;
        }

        /// <summary>
        /// Publishes one captured generated topic through the typed binding
        /// registered for the same source component and topic.
        /// </summary>
        internal TerunTransportPublishResult PublishGenerated(
            in TerunGeneratedTransportPublishRequest request)
        {
            if (_stopping || !_providerSessionActive)
            {
                return TerunTransportPublishResult.Unavailable(
                    "The R2FU custom publisher hub is stopped.");
            }

            var source = request.Source as UnityEngine.Object;
            if (source == null)
            {
                return TerunTransportPublishResult.Rejected(
                    "The generated source is not a live Unity component.");
            }

            return PublishGenerated(
                _bindings,
                source.GetInstanceID(),
                in request);
        }

        internal static ITerunRos2CustomPublisherHostedBinding FindGeneratedBinding(
            IReadOnlyList<ITerunRos2CustomPublisherHostedBinding> bindings,
            int sourceInstanceId,
            string topic)
        {
            var count = bindings == null ? 0 : bindings.Count;
            for (var index = 0; index < count; index++)
            {
                var binding = bindings[index];
                if (binding != null
                    && !binding.IsStopped
                    && binding.SourceInstanceId == sourceInstanceId
                    && string.Equals(
                        binding.Topic,
                        topic,
                        StringComparison.Ordinal))
                {
                    return binding;
                }
            }

            return null;
        }

        internal static TerunTransportPublishResult PublishGenerated(
            IReadOnlyList<ITerunRos2CustomPublisherHostedBinding> bindings,
            int sourceInstanceId,
            in TerunGeneratedTransportPublishRequest request)
        {
            var selected = FindGeneratedBinding(
                bindings,
                sourceInstanceId,
                request.Topic);
            if (selected == null)
            {
                return TerunTransportPublishResult.Unavailable(
                    "The R2FU custom publisher for this topic is not ready.");
            }

            ITerunGeneratedMemberAccess member = null;
            var memberCount = request.Source.TerunTransport_MemberCount;
            for (var index = 0; index < memberCount; index++)
            {
                var candidate = request.Source.TerunTransport_GetMember(index);
                if (candidate == null
                    || !candidate.CanRead
                    || (candidate.Flow != TerunFlow.Publish
                        && candidate.Flow != TerunFlow.PublishAndSubscribe)
                    || !string.Equals(
                        candidate.Topic,
                        request.Topic,
                        StringComparison.Ordinal))
                {
                    continue;
                }

                if (member != null)
                {
                    return TerunTransportPublishResult.Rejected(
                        "R2FU custom publishing requires exactly one generated member per topic.");
                }
                member = candidate;
            }

            if (member == null)
            {
                return TerunTransportPublishResult.Rejected(
                    "The generated source has no readable R2FU member for this topic.");
            }

            return selected.PublishGenerated(member, request.LogTimeNs);
        }

        internal TerunTransportDirectionStatus CaptureTransportStatus()
        {
            var bindingIdentities = new HashSet<string>(StringComparer.Ordinal);
            var readyIdentities = new HashSet<string>(StringComparer.Ordinal);
            var observedIdentities = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < _bindings.Count; index++)
            {
                var binding = _bindings[index];
                var identity = binding?.Identity;
                if (string.IsNullOrEmpty(identity))
                    continue;
                bindingIdentities.Add(identity);
                observedIdentities.Add(identity);
                if (!binding.IsStopped)
                    readyIdentities.Add(identity);
            }

            observedIdentities.UnionWith(_nativeDemand);
            observedIdentities.UnionWith(_terminalRegistrationFailures);

            var failedIdentities = new HashSet<string>(StringComparer.Ordinal);
            foreach (var identity in bindingIdentities)
                if (!readyIdentities.Contains(identity))
                    failedIdentities.Add(identity);
            foreach (var identity in _terminalRegistrationFailures)
                if (!bindingIdentities.Contains(identity))
                    failedIdentities.Add(identity);

            return BuildTransportStatus(
                _providerSessionActive,
                _stopping,
                _scanCompleted,
                observedIdentities.Count,
                readyIdentities.Count,
                failedIdentities.Count);
        }

        internal static int CountFailedContracts(
            int bindingCount,
            int readyContracts,
            int terminalFailureCount)
            => Math.Max(0, bindingCount - readyContracts)
               + Math.Max(0, terminalFailureCount);

        internal static int CountObservedContracts(
            int observedContracts,
            int bindingCount,
            int terminalFailureCount)
            => Math.Max(observedContracts, bindingCount)
               + Math.Max(0, terminalFailureCount);

        internal static int CountUnobservedTerminalFailures(
            ISet<string> terminalFailures,
            IReadOnlyList<ITerunRos2CustomPublisherHostedBinding> bindings,
            ISet<string> nativeDemand)
        {
            if (terminalFailures == null || terminalFailures.Count == 0)
                return 0;

            var observed = new HashSet<string>(StringComparer.Ordinal);
            if (nativeDemand != null)
                observed.UnionWith(nativeDemand);
            if (bindings != null)
            {
                for (var index = 0; index < bindings.Count; index++)
                {
                    var identity = bindings[index]?.Identity;
                    if (!string.IsNullOrEmpty(identity))
                        observed.Add(identity);
                }
            }

            var unobserved = 0;
            foreach (var identity in terminalFailures)
                if (!observed.Contains(identity))
                    unobserved++;
            return unobserved;
        }

        internal static int CountUnboundTerminalFailures(
            ISet<string> terminalFailures,
            IReadOnlyList<ITerunRos2CustomPublisherHostedBinding> bindings)
        {
            if (terminalFailures == null || terminalFailures.Count == 0)
                return 0;

            var bound = new HashSet<string>(StringComparer.Ordinal);
            if (bindings != null)
            {
                for (var index = 0; index < bindings.Count; index++)
                {
                    var identity = bindings[index]?.Identity;
                    if (!string.IsNullOrEmpty(identity))
                        bound.Add(identity);
                }
            }

            var unbound = 0;
            foreach (var identity in terminalFailures)
                if (!bound.Contains(identity))
                    unbound++;
            return unbound;
        }

        internal static TerunTransportDirectionStatus BuildTransportStatus(
            bool sessionActive,
            bool stopping,
            bool scanCompleted,
            int observedContracts,
            int readyContracts,
            int failedContracts)
        {
            if (!sessionActive || stopping)
            {
                return new TerunTransportDirectionStatus(
                    TerunTransportDirection.Publish,
                    selected: true,
                    TerunTransportObservedState.Stopped,
                    0,
                    0,
                    0);
            }

            var pending = observedContracts - readyContracts - failedContracts;
            var state = failedContracts != 0
                ? readyContracts == 0
                    ? TerunTransportObservedState.Failed
                    : TerunTransportObservedState.Degraded
                : !scanCompleted || pending != 0
                    ? readyContracts == 0
                        ? TerunTransportObservedState.Starting
                        : TerunTransportObservedState.Degraded
                    : TerunTransportObservedState.Ready;
            TerunTransportDiagnostic? diagnostic = failedContracts != 0
                ? new TerunTransportDiagnostic(
                    "R2FU002",
                    "One or more native publisher bindings stopped.")
                : !scanCompleted || pending != 0
                    ? new TerunTransportDiagnostic(
                        "R2FU001",
                        "Native publisher bindings are waiting for runtime readiness.")
                    : (TerunTransportDiagnostic?)null;
            return new TerunTransportDirectionStatus(
                TerunTransportDirection.Publish,
                selected: true,
                state,
                observedContracts,
                readyContracts,
                failedContracts,
                diagnostic);
        }

    }
}
#endif
