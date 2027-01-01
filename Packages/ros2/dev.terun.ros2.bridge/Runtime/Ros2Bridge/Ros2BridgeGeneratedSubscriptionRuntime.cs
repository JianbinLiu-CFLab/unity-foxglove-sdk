// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Ros2Bridge
// Purpose: Main-thread dispatch over shared bounded Bridge subscription leases.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Threading;
using Terun;
using Unity.FoxgloveSDK.Components;
using Unity2Foxglove.Ros2Bridge.Protocol;

namespace Unity2Foxglove.Ros2Bridge
{
    internal sealed partial class Ros2BridgeGeneratedSubscriptionRuntime :
        IDisposable
    {
        private sealed class ContractObservation
        {
            internal ContractObservation(ulong contractId, ulong touched)
            {
                ContractId = contractId;
                State = Ros2BridgeGeneratedSubscriptionState.Pending;
                LastTouched = touched;
            }

            internal ulong ContractId;
            internal Ros2BridgeGeneratedSubscriptionState State;
            internal long Attempts;
            internal long AcceptedLeases;
            internal long ReleasedLeases;
            internal int ActiveLeases;
            internal long ReceivedFrames;
            internal long AppliedFrames;
            internal long RejectedAttempts;
            internal long UnavailableAttempts;
            internal long FailedFrames;
            internal long StateTransitions;
            internal string LastReason = string.Empty;
            internal ulong LastTouched;

            internal Ros2BridgeGeneratedSubscriptionSnapshot Snapshot()
                => new Ros2BridgeGeneratedSubscriptionSnapshot(
                    ContractId,
                    State,
                    Attempts,
                    AcceptedLeases,
                    ReleasedLeases,
                    ActiveLeases,
                    ReceivedFrames,
                    AppliedFrames,
                    RejectedAttempts,
                    UnavailableAttempts,
                    FailedFrames,
                    StateTransitions,
                    LastReason);
        }

        private sealed class SubscriptionLease :
            ITerunTransportSubscriptionLease
        {
            private Ros2BridgeGeneratedSubscriptionRuntime _owner;
            private IRos2BridgeContractLease _physicalLease;
            private int _released;

            internal SubscriptionLease(
                Ros2BridgeGeneratedSubscriptionRuntime owner,
                Ros2BridgeSessionContract contract,
                TerunTransportSubscribeRoute route,
                IRos2BridgeContractLease physicalLease)
            {
                _owner = owner;
                Contract = contract;
                Route = route;
                _physicalLease = physicalLease;
            }

            public TerunTransportId Id => Contract.ProviderId;

            public ulong Generation => Contract.Generation;

            internal Ros2BridgeSessionContract Contract { get; }

            internal TerunTransportSubscribeRoute Route { get; }

            internal bool IsReleased
                => Volatile.Read(ref _released) != 0;

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _released, 1) != 0)
                    return;
                var owner = Interlocked.Exchange(ref _owner, null);
                var physical = Interlocked.Exchange(
                    ref _physicalLease,
                    null);
                owner?.Release(this);
                physical?.Dispose();
            }
        }

        private readonly object _gate = new object();
        private readonly Ros2BridgeRuntime _runtime;
        private readonly TerunTransportId _providerId;
        private readonly ulong _generation;
        private readonly Dictionary<ulong, List<SubscriptionLease>>
            _byContractId =
                new Dictionary<ulong, List<SubscriptionLease>>();
        private readonly Dictionary<ulong, ContractObservation>
            _observations =
                new Dictionary<ulong, ContractObservation>();
        private readonly int _observationCapacity =
            checked((int)U2R2ProtocolLimits.Default.MaxContracts);
        private ulong _observationClock;
        private bool _disposed;

        internal Ros2BridgeGeneratedSubscriptionRuntime(
            Ros2BridgeRuntime runtime,
            TerunTransportId providerId,
            ulong generation)
        {
            _runtime = runtime
                ?? throw new ArgumentNullException(nameof(runtime));
            _providerId = providerId;
            if (generation == 0)
                throw new ArgumentOutOfRangeException(nameof(generation));
            _generation = generation;
        }

        internal TerunTransportSubscribeResult Subscribe(
            in TerunTransportSubscribeRoute route)
        {
            var contractId = BuildContractId(route);
            if (!TryBeginObservation(
                    contractId,
                    out var observation,
                    out var observationReason))
            {
                return TerunTransportSubscribeResult.Rejected(
                    observationReason);
            }
            if (!string.Equals(
                    route.MessageEncoding,
                    "cdr",
                    StringComparison.Ordinal))
            {
                const string reason =
                    "ROS2 Bridge subscriptions require exact 'cdr' encoding.";
                CompleteAttempt(
                    observation,
                    Ros2BridgeGeneratedSubscriptionState.Rejected,
                    reason);
                return TerunTransportSubscribeResult.Rejected(reason);
            }
            if (string.IsNullOrWhiteSpace(route.LogicalSchemaName))
            {
                const string reason =
                    "ROS2 Bridge subscriptions require a canonical ROS message type.";
                CompleteAttempt(
                    observation,
                    Ros2BridgeGeneratedSubscriptionState.Rejected,
                    reason);
                return TerunTransportSubscribeResult.Rejected(reason);
            }
            if (route.MaxPayloadBytes <= 0
                || route.MaxPayloadBytes
                > Ros2BridgeFrameWriter.MaxPayloadBytes)
            {
                const string reason =
                    "ROS2 Bridge subscription payload bounds exceed the wire limit.";
                CompleteAttempt(
                    observation,
                    Ros2BridgeGeneratedSubscriptionState.Rejected,
                    reason);
                return TerunTransportSubscribeResult.Rejected(reason);
            }

            lock (_gate)
            {
                if (_disposed)
                {
                    const string reason =
                        "ROS2 Bridge subscription runtime has ended.";
                    CompleteAttemptLocked(
                        observation,
                        Ros2BridgeGeneratedSubscriptionState.Stopped,
                        reason);
                    return TerunTransportSubscribeResult.Unavailable(reason);
                }
            }

            Ros2BridgeSessionContract contract;
            try
            {
                contract = new Ros2BridgeSessionContract(
                    _providerId,
                    TerunTransportDirection.Subscribe,
                    route.Topic,
                    route.LogicalSchemaName,
                    ResolveQos(route.DeliveryPolicy),
                    BuildBindingId(route),
                    contractId,
                    _generation);
            }
            catch (Exception exception) when (
                exception is ArgumentException
                || exception is InvalidOperationException
                || exception is OverflowException)
            {
                var reason = Bound(exception.Message);
                CompleteAttempt(
                    observation,
                    Ros2BridgeGeneratedSubscriptionState.Rejected,
                    reason);
                return TerunTransportSubscribeResult.Rejected(reason);
            }

            var acquired = _runtime.TryAcquireSubscription(
                contract,
                out var physicalLease);
            if (!acquired.IsAccepted || physicalLease == null)
            {
                var reason = Bound(acquired.Reason);
                var state = acquired.State switch
                {
                    Ros2BridgeSessionResultState.Rejected =>
                        Ros2BridgeGeneratedSubscriptionState.Rejected,
                    Ros2BridgeSessionResultState.Faulted =>
                        Ros2BridgeGeneratedSubscriptionState.Faulted,
                    _ => Ros2BridgeGeneratedSubscriptionState.Unavailable
                };
                CompleteAttempt(observation, state, reason);
                return acquired.State switch
                {
                    Ros2BridgeSessionResultState.Rejected =>
                        TerunTransportSubscribeResult.Rejected(
                            reason),
                    Ros2BridgeSessionResultState.Faulted =>
                        TerunTransportSubscribeResult.Failed(
                            reason),
                    _ => TerunTransportSubscribeResult.Unavailable(
                        reason)
                };
            }

            var lease = new SubscriptionLease(
                this,
                contract,
                route,
                physicalLease);
            var stoppedDuringRegistration = false;
            List<SubscriptionLease> subscribers = null;
            lock (_gate)
            {
                if (_disposed)
                {
                    stoppedDuringRegistration = true;
                }
                else if (!_byContractId.TryGetValue(
                        contract.ContractId,
                        out subscribers))
                {
                    subscribers = new List<SubscriptionLease>();
                    _byContractId.Add(
                        contract.ContractId,
                        subscribers);
                }
                if (!stoppedDuringRegistration)
                    subscribers.Add(lease);
            }
            if (stoppedDuringRegistration)
            {
                lease.Dispose();
                const string reason =
                    "ROS2 Bridge subscription runtime ended during registration.";
                CompleteAttempt(
                    observation,
                    Ros2BridgeGeneratedSubscriptionState.Stopped,
                    reason);
                return TerunTransportSubscribeResult.Unavailable(reason);
            }
            CompleteAccepted(observation);
            return TerunTransportSubscribeResult.Accepted(lease);
        }

        internal int Pump(int maxFrames)
        {
            if (maxFrames <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxFrames));
            var processed = 0;
            while (processed < maxFrames
                   && _runtime.TryBeginInboundApply(out var apply))
            {
                using (apply)
                {
                    processed++;
                    if (!apply.CanApply)
                    {
                        apply.MarkDecodeFailure(
                            "The Bridge inbound apply lease became stale before dispatch.");
                        continue;
                    }

                    SubscriptionLease[] subscribers;
                    lock (_gate)
                    {
                        subscribers = _disposed
                            || !_byContractId.TryGetValue(
                                apply.Frame.Contract.ContractId,
                                out var active)
                            ? Array.Empty<SubscriptionLease>()
                            : active
                                .Where(value => !value.IsReleased)
                                .ToArray();
                    }
                    RecordReceived(apply.Frame.Contract.ContractId);
                    if (subscribers.Length == 0)
                    {
                        const string reason =
                            "The Bridge inbound contract has no active generated source.";
                        RecordFault(
                            apply.Frame.Contract.ContractId,
                            reason);
                        apply.MarkDecodeFailure(reason);
                        continue;
                    }

                    // Manual routes may retain the payload after this apply
                    // lease returns its pooled frame. Copy before dispatch so
                    // callbacks never observe storage that can be reused by
                    // a later inbound message.
                    var ownedPayload = apply.Frame.Payload.ToArray();
                    Exception first = null;
                    for (var index = 0;
                         index < subscribers.Length;
                         index++)
                    {
                        if (subscribers[index].IsReleased)
                            continue;
                        if (!apply.CanApply)
                        {
                            first ??= new InvalidOperationException(
                                "The Bridge inbound apply lease became stale during dispatch.");
                            break;
                        }
                        try
                        {
                            subscribers[index].Route.OnPayload(
                                ownedPayload,
                                apply.Frame.ReceiveTimeNs,
                                apply.Frame.Sequence);
                        }
                        catch (Exception exception)
                        {
                            first ??= exception;
                        }
                    }
                    if (first == null)
                    {
                        RecordApplied(apply.Frame.Contract.ContractId);
                        apply.MarkApplied();
                    }
                    else
                    {
                        var reason = Bound(first.Message);
                        RecordFault(
                            apply.Frame.Contract.ContractId,
                            reason);
                        apply.MarkDecodeFailure(reason);
                    }
                }
            }
            return processed;
        }

        private void Release(SubscriptionLease lease)
        {
            lock (_gate)
            {
                if (!_byContractId.TryGetValue(
                        lease.Contract.ContractId,
                        out var subscribers))
                {
                    return;
                }
                subscribers.Remove(lease);
                if (subscribers.Count == 0)
                {
                    _byContractId.Remove(
                        lease.Contract.ContractId);
                }
                if (_observations.TryGetValue(
                        lease.Contract.ContractId,
                        out var observation))
                {
                    if (observation.ActiveLeases > 0)
                        observation.ActiveLeases--;
                    observation.ReleasedLeases = SaturatingIncrement(
                        observation.ReleasedLeases);
                    TouchLocked(observation);
                    if (observation.ActiveLeases == 0)
                    {
                        SetStateLocked(
                            observation,
                            Ros2BridgeGeneratedSubscriptionState.Stopped,
                            string.Empty);
                    }
                }
            }
        }

        public void Dispose()
        {
            SubscriptionLease[] leases;
            lock (_gate)
            {
                if (_disposed)
                    return;
                _disposed = true;
                leases = _byContractId.Values
                    .SelectMany(value => value)
                    .ToArray();
                _byContractId.Clear();
                foreach (var observation in _observations.Values)
                {
                    observation.ActiveLeases = 0;
                    SetStateLocked(
                        observation,
                        Ros2BridgeGeneratedSubscriptionState.Stopped,
                        string.Empty);
                }
            }
            Exception first = null;
            for (var index = leases.Length - 1;
                 index >= 0;
                 index--)
            {
                try
                {
                    leases[index].Dispose();
                }
                catch (Exception exception)
                {
                    first ??= exception;
                }
            }
            if (first != null)
                throw first;
        }
    }
}
