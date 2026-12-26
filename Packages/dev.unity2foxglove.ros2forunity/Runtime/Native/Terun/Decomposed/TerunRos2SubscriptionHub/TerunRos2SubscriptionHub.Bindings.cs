// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: Hidden main-thread host for generated native Terun subscriptions.

#if UNITY2FOXGLOVE_ROS2_FOR_UNITY
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using Unity.FoxgloveSDK.Components;
using Unity.Profiling;
using UnityEngine;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    internal sealed partial class TerunRos2SubscriptionHub : MonoBehaviour
    {
        private sealed class CollectingRegistrar : ITerunRos2SubscriptionRegistrar
        {
            private readonly TerunRos2SubscriptionHub _hub;
            private readonly SourceCandidate _source;

            internal CollectingRegistrar(TerunRos2SubscriptionHub hub, SourceCandidate source)
            {
                _hub = hub;
                _source = source;
            }

            public void Register<T>(TerunRos2GeneratedContract contract,
                Func<T, TerunRos2CopyContext, T> copy, Action<T> dispose,
                Action<T> apply, Func<T, bool> clearIfOwned,
                Func<T, T, bool> valuesEqual, Func<bool> consumeTrigger,
                Func<bool> canApply)
                where T : ROS2.Message, new()
                => TerunRos2RegistrationIsolation.TryRun(
                    () => _hub.AddBinding(
                        _source,
                        contract,
                        copy,
                        dispose,
                        apply,
                        clearIfOwned,
                        valuesEqual,
                        consumeTrigger,
                        canApply),
                    exception => _hub.RecordFailed(
                        _source.InstanceId + "|" + contract.Id,
                        contract,
                        exception));

            public void RegisterStream<TTransport, TSample>(
                TerunRos2GeneratedContract contract,
                Func<bool> tryAdmitInput,
                Func<TTransport, TerunRos2CopyContext, TSample> materializeOwned,
                Action<TSample> transferOwned,
                Action clearOwned,
                Func<bool> cancelAdmissionCredit = null)
                where TTransport : ROS2.Message, new()
                => TerunRos2RegistrationIsolation.TryRun(
                    () => _hub.AddStreamBinding(
                        _source,
                        contract,
                        tryAdmitInput,
                        cancelAdmissionCredit,
                        materializeOwned,
                        transferOwned,
                        clearOwned),
                    exception => _hub.RecordFailed(
                        _source.InstanceId + "|" + contract.Id,
                        contract,
                        exception));
        }

        internal static bool IsSelfOrigin(
            string endpointIdentity,
            string candidateOrigin,
            string generatedSourceOrigin)
        {
            if (string.IsNullOrWhiteSpace(candidateOrigin))
                return false;

            return (!string.IsNullOrWhiteSpace(generatedSourceOrigin)
                    && string.Equals(
                        candidateOrigin,
                        generatedSourceOrigin,
                        StringComparison.Ordinal))
                   || TerunRos2CustomOriginRegistry.IsCurrentOrigin(
                       endpointIdentity,
                       candidateOrigin);
        }

        private readonly struct SourceCandidate
        {
            internal SourceCandidate(
                MonoBehaviour behaviour,
                ITerunRos2SubscriptionSource native,
                ITerunRos2CustomSubscriptionSource custom)
            {
                Behaviour = behaviour;
                Native = native;
                Custom = custom;
                TypeName = behaviour.GetType().FullName ?? string.Empty;
                InstanceId = behaviour.GetInstanceID();
                Key = new TerunRos2DiscoveryKey(TypeName, InstanceId, string.Empty, string.Empty);
            }

            internal MonoBehaviour Behaviour { get; }
            internal ITerunRos2SubscriptionSource Native { get; }
            internal ITerunRos2CustomSubscriptionSource Custom { get; }
            internal string TypeName { get; }
            internal int InstanceId { get; }
            internal TerunRos2DiscoveryKey Key { get; }
        }

        private sealed class HostedBinding : ITerunRos2SubscriptionHostedCleanup
        {
            private readonly MonoBehaviour _source;
            private readonly int _sourceInstanceId;
            private readonly TerunRos2ApplyRateGate _rateGate;

            internal HostedBinding(MonoBehaviour source, int sourceInstanceId, string identity,
                TerunRos2DiscoveryKey key, ITerunRos2HostBinding binding, double rateLimitHz)
            {
                _source = source;
                _sourceInstanceId = sourceInstanceId;
                Identity = identity;
                Key = key;
                Binding = binding;
                _rateGate = new TerunRos2ApplyRateGate(Math.Max(1d, rateLimitHz));
            }

            internal string Identity { get; }
            internal int SourceInstanceId => _sourceInstanceId;
            internal TerunRos2DiscoveryKey Key { get; }
            internal ITerunRos2HostBinding Binding { get; }

            internal bool IsCurrent(
                ulong generation,
                HashSet<int> seenSources,
                HashSet<string> seenEndpoints)
                => _source != null
                   && _source.isActiveAndEnabled
                   && seenSources.Contains(_sourceInstanceId)
                   && seenEndpoints.Contains(Identity)
                   && generation <= long.MaxValue
                   && Binding.SessionGeneration == (long)generation;

            internal bool TryDrain(double nowSeconds, long generation, out Exception failure)
            {
                failure = null;
                if (!_rateGate.IsAllowed(nowSeconds))
                    return false;
                if (!TerunRos2ApplyIsolation.TryRun(Binding, generation, nowSeconds, out failure))
                    return false;
                _rateGate.MarkApplied(nowSeconds);
                return true;
            }

            internal void Stop() => Binding.Stop();

            internal bool CleanupComplete
                => !(Binding is ITerunRos2DeferredCleanupStatus deferred)
                   || deferred.CleanupComplete;

            bool ITerunRos2SubscriptionHostedCleanup.CleanupComplete
                => CleanupComplete;

            void ITerunRos2SubscriptionHostedCleanup.Stop()
                => Stop();
        }
    }
}
#endif
