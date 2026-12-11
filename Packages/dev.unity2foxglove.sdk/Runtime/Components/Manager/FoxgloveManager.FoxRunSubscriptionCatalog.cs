// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Manager-owned FoxRun subscription-contract directory service.

using System.Threading;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Unity.FoxgloveSDK.Components
{
    public partial class FoxgloveManager
    {
        private const string FoxRunSubscriptionCatalogServiceName = "/foxrun/subscription-contracts";
        private uint _foxRunSubscriptionCatalogServiceId;
        private int _warnedAboutLegacyFoxRunCatalog;

        private void RegisterFoxRunSubscriptionCatalogService()
        {
            if (_foxRunSubscriptionCatalogServiceId != 0)
                return;

            _foxRunSubscriptionCatalogServiceId = RegisterService(
                FoxRunSubscriptionCatalogServiceSchemas.Describe(FoxRunSubscriptionCatalogServiceName),
                HandleFoxRunSubscriptionCatalogRequest);
        }

        private void UnregisterFoxRunSubscriptionCatalogService()
        {
            if (_foxRunSubscriptionCatalogServiceId == 0)
                return;

            // Teardown may have already retired the active session while a
            // failed cleanup retry still owns the shared registry. Use the
            // runtime's cleanup-aware path so this manager-owned service can be
            // removed without admitting a new user mutation into that epoch.
            if (_runtime == null
                || _runtime.UnregisterServiceDuringCleanup(_foxRunSubscriptionCatalogServiceId))
            {
                _foxRunSubscriptionCatalogServiceId = 0;
            }
        }

        private JToken HandleFoxRunSubscriptionCatalogRequest(JToken request)
        {
            var objectRequest = request as JObject;
            var requestedTopic = objectRequest?.Value<string>("topic");
            var includeDescriptor = objectRequest?.Value<bool?>("includeDescriptor") == true;
            var subscriptionPolicy = ActiveFoxRunSubscriptionSessionPolicy;
            var response = FoxRunSubscriptionCatalog.BuildResponse(
                FoxRunSchemaInfoRegistry.Current,
                subscriptionPolicy.SubscriptionsEnabled && IsFoxRunInboundAuthorized,
                ActiveFoxRunPublishEncoding,
                subscriptionPolicy.WebSocketEncoding,
                subscriptionPolicy.DefaultProvider.Value,
                subscriptionPolicy.TransportAdmissionRateLimitHz,
                requestedTopic,
                includeDescriptor);
            var reason = response.Value<string>("catalogUnavailableReason");
            if (reason != null && Interlocked.Exchange(ref _warnedAboutLegacyFoxRunCatalog, 1) == 0)
                Debug.LogWarning("[FoxRun] " + reason);
            return response;
        }
    }

}
