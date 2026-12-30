// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Owns the Terun subscription session independently of server output.

using System;
using UnityEngine;

namespace Unity.FoxgloveSDK.Components
{
    public partial class FoxgloveManager
    {
        private readonly TerunSubscriptionSessionState _terunSubscriptionSessionState = new();

        /// <summary>Current immutable subscription-session snapshot.</summary>
        public TerunSubscriptionSessionPolicy ActiveTerunSubscriptionSessionPolicy =>
            _terunSubscriptionSessionState.Current;

        /// <summary>
        /// Raised when subscriptions begin or end. Optional providers can use
        /// the session generation to reject stale callbacks and diagnostics.
        /// Callbacks run on the Unity main thread after the current snapshot has been updated.
        /// Late subscribers must read ActiveTerunSubscriptionSessionPolicy immediately after attaching.
        /// </summary>
        public event Action<TerunSubscriptionSessionPolicy> TerunSubscriptionSessionChanged;

        internal void BeginTerunSubscriptionSessionIfNeeded()
        {
            if (!_enableTerunInbound
                || _terunSubscriptionSessionState.Current.SubscriptionsEnabled)
            {
                return;
            }

            var policy = _terunSubscriptionSessionState.BeginIfNeeded(
                DefaultTerunSubscribeTransportId,
                DefaultTerunSubscriptionEncoding,
                TerunDeliveryPolicy.ProviderDefault,
                ConfiguredTerunSubscriptionMaxMessagesPerSecondPerTopic,
                ConfiguredTerunDefaultSubscribeRateHz,
                TerunSubscriptionMaxPayloadBytes);
            NotifyTerunSubscriptionSessionChanged(policy);
        }

        internal void EndTerunSubscriptionSession()
        {
            if (!_terunSubscriptionSessionState.Current.SubscriptionsEnabled)
                return;

            var policy = _terunSubscriptionSessionState.End();
            NotifyTerunSubscriptionSessionChanged(policy);
        }

        private void NotifyTerunSubscriptionSessionChanged(
            TerunSubscriptionSessionPolicy policy)
        {
            var handlers = TerunSubscriptionSessionChanged;
            if (handlers == null)
                return;

            foreach (var subscriber in handlers.GetInvocationList())
            {
                try
                {
                    ((Action<TerunSubscriptionSessionPolicy>)subscriber)(policy);
                }
                catch (Exception ex)
                {
                    // Notification happens only on begin/end transitions, bounding
                    // failure logging while allowing later observers to run.
                    Debug.LogException(ex);
                }
            }
        }

        private void SyncTerunSubscriptionSession()
        {
            if (_activeTerunTransportSession == null
                && !BeginTerunTransportSessionIfNeeded())
            {
                EndTerunSubscriptionSession();
                return;
            }

            BeginTerunPublishSessionIfNeeded();
            if (_enableTerunInbound)
                BeginTerunSubscriptionSessionIfNeeded();
            else
                EndTerunSubscriptionSession();
        }
    }
}
