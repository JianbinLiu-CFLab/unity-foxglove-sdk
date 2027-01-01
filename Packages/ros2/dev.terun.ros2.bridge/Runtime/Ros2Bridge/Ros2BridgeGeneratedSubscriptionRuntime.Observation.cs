// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: Contract observation, hashing, QoS resolution, and snapshots for Ros2BridgeGeneratedSubscriptionRuntime.

using System;
using System.Globalization;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2Bridge.Protocol;

namespace Unity2Foxglove.Ros2Bridge
{
    internal sealed partial class Ros2BridgeGeneratedSubscriptionRuntime
    {
        internal Ros2BridgeInboundStatsSnapshot GetStatsSnapshot()
            => _runtime.GetInboundStatsSnapshot();

        internal int ObservedContractCount
        {
            get
            {
                lock (_gate)
                    return _observations.Count;
            }
        }

        internal Ros2BridgeSubscriptionObservationSnapshot
            GetObservationSnapshot()
        {
            lock (_gate)
            {
                var observed = 0;
                var active = 0;
                var pending = 0;
                var unavailable = 0;
                var rejected = 0;
                var faulted = 0;
                var selectedContractId = ulong.MaxValue;
                var selectedReason = string.Empty;
                foreach (var observation in _observations.Values)
                {
                    if (observation.State
                            == Ros2BridgeGeneratedSubscriptionState.Stopped
                        && observation.ActiveLeases == 0)
                    {
                        continue;
                    }
                    observed++;
                    switch (observation.State)
                    {
                        case Ros2BridgeGeneratedSubscriptionState.Active:
                            active++;
                            break;
                        case Ros2BridgeGeneratedSubscriptionState.Pending:
                        case Ros2BridgeGeneratedSubscriptionState.Stopped:
                            pending++;
                            break;
                        case Ros2BridgeGeneratedSubscriptionState.Unavailable:
                            unavailable++;
                            break;
                        case Ros2BridgeGeneratedSubscriptionState.Rejected:
                            rejected++;
                            break;
                        case Ros2BridgeGeneratedSubscriptionState.Faulted:
                            faulted++;
                            break;
                    }
                    if (!string.IsNullOrWhiteSpace(observation.LastReason)
                        && observation.ContractId < selectedContractId)
                    {
                        selectedContractId = observation.ContractId;
                        selectedReason = observation.LastReason;
                    }
                }
                return new Ros2BridgeSubscriptionObservationSnapshot(
                    observed,
                    active,
                    pending,
                    unavailable,
                    rejected,
                    faulted,
                    selectedReason);
            }
        }

        internal bool TryGetContractSnapshot(
            in TerunTransportSubscribeRoute route,
            out Ros2BridgeGeneratedSubscriptionSnapshot snapshot)
        {
            var contractId = BuildContractId(route);
            lock (_gate)
            {
                if (_observations.TryGetValue(
                        contractId,
                        out var observation))
                {
                    snapshot = observation.Snapshot();
                    return true;
                }
            }
            snapshot = default;
            return false;
        }

        private string BuildBindingId(
            in TerunTransportSubscribeRoute route)
            => _providerId.Value
               + "/subscribe/"
               + route.StableMemberId;

        private ulong BuildContractId(
            in TerunTransportSubscribeRoute route)
        {
            const ulong offset = 14695981039346656037UL;
            const ulong prime = 1099511628211UL;
            var hash = offset;
            AppendHash(ref hash, _providerId.Value, prime);
            AppendHash(
                ref hash,
                _generation.ToString(CultureInfo.InvariantCulture),
                prime);
            AppendHash(ref hash, route.StableMemberId, prime);
            AppendHash(ref hash, route.Topic, prime);
            AppendHash(ref hash, route.LogicalSchemaName, prime);
            AppendHash(ref hash, route.MessageEncoding, prime);
            AppendHash(
                ref hash,
                ((int)route.DeliveryPolicy.Reliability).ToString(
                    CultureInfo.InvariantCulture),
                prime);
            AppendHash(
                ref hash,
                ((int)route.DeliveryPolicy.Durability).ToString(
                    CultureInfo.InvariantCulture),
                prime);
            AppendHash(
                ref hash,
                ((int)route.DeliveryPolicy.History).ToString(
                    CultureInfo.InvariantCulture),
                prime);
            AppendHash(
                ref hash,
                route.DeliveryPolicy.Depth.ToString(
                    CultureInfo.InvariantCulture),
                prime);
            return hash == 0 ? 1UL : hash;
        }

        private bool TryBeginObservation(
            ulong contractId,
            out ContractObservation observation,
            out string reason)
        {
            lock (_gate)
            {
                if (!_observations.TryGetValue(
                        contractId,
                        out observation))
                {
                    if (_observations.Count >= _observationCapacity
                        && !TryEvictTerminalObservationLocked())
                    {
                        reason =
                            "ROS2 Bridge generated subscription observation capacity is exhausted.";
                        return false;
                    }
                    observation = new ContractObservation(
                        contractId,
                        NextObservationClockLocked());
                    _observations.Add(contractId, observation);
                }
                observation.Attempts = SaturatingIncrement(
                    observation.Attempts);
                TouchLocked(observation);
                if (observation.ActiveLeases == 0)
                {
                    SetStateLocked(
                        observation,
                        _disposed
                            ? Ros2BridgeGeneratedSubscriptionState.Stopped
                            : Ros2BridgeGeneratedSubscriptionState.Pending,
                        string.Empty);
                }
                reason = string.Empty;
                return true;
            }
        }

        private void CompleteAccepted(ContractObservation observation)
        {
            lock (_gate)
            {
                observation.AcceptedLeases = SaturatingIncrement(
                    observation.AcceptedLeases);
                if (observation.ActiveLeases < int.MaxValue)
                    observation.ActiveLeases++;
                SetStateLocked(
                    observation,
                    Ros2BridgeGeneratedSubscriptionState.Active,
                    string.Empty);
            }
        }

        private void CompleteAttempt(
            ContractObservation observation,
            Ros2BridgeGeneratedSubscriptionState state,
            string reason)
        {
            lock (_gate)
                CompleteAttemptLocked(observation, state, reason);
        }

        private void CompleteAttemptLocked(
            ContractObservation observation,
            Ros2BridgeGeneratedSubscriptionState state,
            string reason)
        {
            switch (state)
            {
                case Ros2BridgeGeneratedSubscriptionState.Rejected:
                    observation.RejectedAttempts = SaturatingIncrement(
                        observation.RejectedAttempts);
                    break;
                case Ros2BridgeGeneratedSubscriptionState.Unavailable:
                    observation.UnavailableAttempts = SaturatingIncrement(
                        observation.UnavailableAttempts);
                    break;
                case Ros2BridgeGeneratedSubscriptionState.Faulted:
                    observation.FailedFrames = SaturatingIncrement(
                        observation.FailedFrames);
                    break;
            }
            if (observation.ActiveLeases == 0)
                SetStateLocked(observation, state, reason);
            else
            {
                observation.LastReason = Bound(reason);
                TouchLocked(observation);
            }
        }

        private void RecordReceived(ulong contractId)
        {
            lock (_gate)
            {
                if (_observations.TryGetValue(
                        contractId,
                        out var observation))
                {
                    observation.ReceivedFrames = SaturatingIncrement(
                        observation.ReceivedFrames);
                    TouchLocked(observation);
                }
            }
        }

        private void RecordApplied(ulong contractId)
        {
            lock (_gate)
            {
                if (_observations.TryGetValue(
                        contractId,
                        out var observation))
                {
                    observation.AppliedFrames = SaturatingIncrement(
                        observation.AppliedFrames);
                    SetStateLocked(
                        observation,
                        observation.ActiveLeases == 0
                            ? Ros2BridgeGeneratedSubscriptionState.Stopped
                            : Ros2BridgeGeneratedSubscriptionState.Active,
                        string.Empty);
                }
            }
        }

        private void RecordFault(ulong contractId, string reason)
        {
            lock (_gate)
            {
                if (_observations.TryGetValue(
                        contractId,
                        out var observation))
                {
                    observation.FailedFrames = SaturatingIncrement(
                        observation.FailedFrames);
                    SetStateLocked(
                        observation,
                        observation.ActiveLeases == 0
                            ? Ros2BridgeGeneratedSubscriptionState.Stopped
                            : Ros2BridgeGeneratedSubscriptionState.Faulted,
                        reason);
                }
            }
        }

        private bool TryEvictTerminalObservationLocked()
        {
            ContractObservation oldest = null;
            foreach (var candidate in _observations.Values)
            {
                if (candidate.ActiveLeases != 0
                    || candidate.State
                    == Ros2BridgeGeneratedSubscriptionState.Pending)
                {
                    continue;
                }
                if (oldest == null
                    || candidate.LastTouched < oldest.LastTouched)
                {
                    oldest = candidate;
                }
            }
            return oldest != null
                   && _observations.Remove(oldest.ContractId);
        }

        private void SetStateLocked(
            ContractObservation observation,
            Ros2BridgeGeneratedSubscriptionState state,
            string reason)
        {
            if (observation.State != state)
            {
                observation.State = state;
                observation.StateTransitions = SaturatingIncrement(
                    observation.StateTransitions);
            }
            observation.LastReason = string.IsNullOrWhiteSpace(reason)
                ? string.Empty
                : Bound(reason);
            TouchLocked(observation);
        }

        private void TouchLocked(ContractObservation observation)
            => observation.LastTouched = NextObservationClockLocked();

        private ulong NextObservationClockLocked()
        {
            if (_observationClock != ulong.MaxValue)
                _observationClock++;
            return _observationClock;
        }

        private static long SaturatingIncrement(long value)
            => value == long.MaxValue ? value : value + 1;

        private static void AppendHash(
            ref ulong hash,
            string value,
            ulong prime)
        {
            value ??= string.Empty;
            unchecked
            {
                hash ^= checked((ulong)value.Length);
                hash *= prime;
                for (var index = 0; index < value.Length; index++)
                {
                    hash ^= value[index];
                    hash *= prime;
                }
            }
        }

        private static TerunResolvedQos ResolveQos(
            TerunDeliveryPolicy policy)
        {
            if (policy.Equals(TerunDeliveryPolicy.ProviderDefault))
                return TerunResolvedQos.Default;
            var baseline = TerunResolvedQos.Default;
            var reliability = policy.Reliability switch
            {
                TerunDeliveryReliability.Reliable =>
                    TerunQosReliability.Reliable,
                TerunDeliveryReliability.BestEffort =>
                    TerunQosReliability.BestEffort,
                TerunDeliveryReliability.SystemDefault =>
                    TerunQosReliability.SystemDefault,
                _ => baseline.Reliability
            };
            var durability = policy.Durability switch
            {
                TerunDeliveryDurability.TransientLocal =>
                    TerunQosDurability.TransientLocal,
                TerunDeliveryDurability.SystemDefault =>
                    TerunQosDurability.SystemDefault,
                _ => baseline.Durability
            };
            var history = policy.History switch
            {
                TerunDeliveryHistory.KeepAll =>
                    TerunQosHistory.KeepAll,
                TerunDeliveryHistory.SystemDefault =>
                    TerunQosHistory.SystemDefault,
                _ => baseline.History
            };
            var depth = history == TerunQosHistory.KeepLast
                ? policy.History == TerunDeliveryHistory.KeepLast
                    ? Math.Max(1, policy.Depth)
                    : baseline.Depth
                : 0;
            var profile =
                reliability == TerunQosReliability.SystemDefault
                && durability == TerunQosDurability.SystemDefault
                && history == TerunQosHistory.SystemDefault
                    ? TerunQosProfile.SystemDefault
                    : TerunQosProfile.Default;
            return new TerunResolvedQos(
                profile,
                reliability,
                durability,
                history,
                depth);
        }

        private static string Bound(string reason)
        {
            if (string.IsNullOrWhiteSpace(reason))
                return "Unspecified ROS2 Bridge subscription failure.";
            var value = reason.Trim();
            return value.Length <= 512
                ? value
                : value.Substring(0, 512);
        }
    }
}
