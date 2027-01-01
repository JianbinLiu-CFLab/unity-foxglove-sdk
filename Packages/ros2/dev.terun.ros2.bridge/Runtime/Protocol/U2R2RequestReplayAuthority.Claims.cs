// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Protocol
// Purpose: Fenced completion, claim rejection, and cancellation paths for U2R2RequestReplayAuthority.

using System;

namespace Unity2Foxglove.Ros2Bridge.Protocol
{
    public sealed partial class U2R2RequestReplayAuthority
    {
        internal void CompleteFenced(
            U2R2ReplayAdmission admission,
            U2R2OutboundFrame exactResponse,
            U2R2ContractKey fenceContract)
            => Finish(
                admission,
                exactResponse,
                priorityFence: true,
                requireClaimed: true,
                fenceContract: fenceContract);

        internal void RejectClaimed(
            U2R2ReplayAdmission admission,
            U2R2OutboundFrame exactErrorResponse)
            => Finish(
                admission,
                exactErrorResponse,
                priorityFence: false,
                requireClaimed: true);

        internal bool TryClaimForContract(
            U2R2ReplayAdmission admission,
            U2R2BoundedOutboundScheduler scheduler)
            => TryClaimForContract(
                admission,
                scheduler,
                operation: null,
                identity: null);

        internal bool TryClaimForContract(
            U2R2ReplayAdmission admission,
            U2R2BoundedOutboundScheduler scheduler,
            U2R2Operation? operation,
            U2R2ContractIdentity identity)
        {
            if (admission == null || scheduler == null)
                return false;
            lock (_gate)
            {
                if (!ReferenceEquals(admission.Owner, this)
                    || admission.Decision != U2R2ReplayDecision.BeginMutation
                    || admission.IsSettled
                    || !_entries.TryGetValue(
                        admission.RequestId,
                        out var entry)
                    || entry.IsCompleted
                    || entry.IsClaimed
                    || !ReferenceEquals(entry.Scheduler, scheduler)
                    || (entry.BoundOperation.HasValue
                        && (operation != entry.BoundOperation.Value
                            || identity == null
                            || !entry.BoundIdentity.Equals(identity))))
                {
                    return false;
                }
                entry.IsClaimed = true;
                return true;
            }
        }

        internal void ReleaseContractClaim(
            U2R2ReplayAdmission admission,
            U2R2BoundedOutboundScheduler scheduler)
        {
            if (admission == null)
                throw new ArgumentNullException(nameof(admission));
            if (scheduler == null)
                throw new ArgumentNullException(nameof(scheduler));
            lock (_gate)
            {
                if (!ReferenceEquals(admission.Owner, this)
                    || admission.Decision != U2R2ReplayDecision.BeginMutation
                    || admission.IsSettled
                    || !_entries.TryGetValue(
                        admission.RequestId,
                        out var entry)
                    || entry.IsCompleted
                    || !entry.IsClaimed
                    || !ReferenceEquals(entry.Scheduler, scheduler))
                {
                    throw new InvalidOperationException(
                        "The U2R2 replay admission has no matching contract claim.");
                }
                entry.IsClaimed = false;
            }
        }

        internal bool IsCachedFor(
            U2R2ReplayAdmission admission,
            U2R2BoundedOutboundScheduler scheduler)
            => IsCachedFor(
                admission,
                scheduler,
                operation: null,
                identity: null);

        internal bool IsCachedFor(
            U2R2ReplayAdmission admission,
            U2R2BoundedOutboundScheduler scheduler,
            U2R2Operation? operation,
            U2R2ContractIdentity identity)
        {
            if (admission == null || scheduler == null)
                return false;
            lock (_gate)
            {
                if (!ReferenceEquals(admission.Owner, this)
                    || admission.Decision != U2R2ReplayDecision.ReplayCached
                    || !admission.IsSettled)
                    return false;
                if (admission.BoundIdentity != null)
                {
                    return ReferenceEquals(admission.BoundScheduler, scheduler)
                           && admission.BoundOperation == operation
                           && identity != null
                           && admission.BoundIdentity.Equals(identity);
                }
                return _entries.TryGetValue(
                           admission.RequestId,
                           out var entry)
                       && entry.IsCompleted
                       && ReferenceEquals(entry.Scheduler, scheduler)
                       && (!entry.BoundOperation.HasValue
                           || (operation == entry.BoundOperation.Value
                               && identity != null
                               && entry.BoundIdentity.Equals(identity)));
            }
        }

        public void CancelPending(U2R2ReplayAdmission admission)
            => Cancel(admission, requireClaimed: false);

        internal void CancelClaimed(U2R2ReplayAdmission admission)
            => Cancel(admission, requireClaimed: true);

        internal bool TryAbandonClaimed(U2R2ReplayAdmission admission)
            => TryAbandon(admission, requireClaimed: true);

        internal bool TryAbandon(
            U2R2ReplayAdmission admission,
            bool requireClaimed)
        {
            if (admission == null)
                return false;
            lock (_gate)
            {
                if (!ReferenceEquals(admission.Owner, this)
                    || admission.IsSettled)
                {
                    return false;
                }
                if (admission.Decision != U2R2ReplayDecision.BeginMutation
                    || !_entries.TryGetValue(admission.RequestId, out var entry)
                    || entry.IsCompleted
                    || entry.IsClaimed != requireClaimed)
                {
                    return false;
                }
                entry.Reservation.Dispose();
                _entries.Remove(admission.RequestId);
                _replayBytes -= checked(
                    (ulong)entry.Request.LongLength
                    + entry.ReservedResponseBytes);
                _outstandingRequests--;
                admission.IsSettled = true;
                return true;
            }
        }

        private void Cancel(
            U2R2ReplayAdmission admission,
            bool requireClaimed)
        {
            if (admission == null)
                throw new ArgumentNullException(nameof(admission));
            lock (_gate)
            {
                if (!ReferenceEquals(admission.Owner, this))
                {
                    throw new InvalidOperationException(
                        "The U2R2 replay admission belongs to another authority.");
                }
                if (admission.IsSettled)
                    return;
                if (admission.Decision != U2R2ReplayDecision.BeginMutation
                    || !_entries.TryGetValue(admission.RequestId, out var entry)
                    || entry.IsCompleted
                    || entry.IsClaimed != requireClaimed)
                {
                    throw new InvalidOperationException(
                        "The U2R2 replay admission is not pending.");
                }
                entry.Reservation.Dispose();
                _entries.Remove(admission.RequestId);
                _replayBytes -= checked(
                    (ulong)entry.Request.LongLength
                    + entry.ReservedResponseBytes);
                _outstandingRequests--;
                admission.IsSettled = true;
            }
        }
    }
}
