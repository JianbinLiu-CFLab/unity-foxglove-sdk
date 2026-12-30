// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Components/Manager
// Purpose: Manager-owned Terun subscription-contract directory service.

using System.Threading;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Unity.FoxgloveSDK.Components
{
    public partial class FoxgloveManager
    {
        private const string TerunSubscriptionCatalogServiceName = "/terun/subscription-contracts";
        private uint _terunSubscriptionCatalogServiceId;
        private int _warnedAboutLegacyTerunCatalog;

        private void RegisterTerunSubscriptionCatalogService()
        {
            if (_terunSubscriptionCatalogServiceId != 0)
                return;

            _terunSubscriptionCatalogServiceId = RegisterService(
                TerunSubscriptionCatalogServiceSchemas.Describe(TerunSubscriptionCatalogServiceName),
                HandleTerunSubscriptionCatalogRequest);
        }

        private void UnregisterTerunSubscriptionCatalogService()
        {
            if (_terunSubscriptionCatalogServiceId == 0)
                return;

            // Teardown may have already retired the active session while a
            // failed cleanup retry still owns the shared registry. Use the
            // runtime's cleanup-aware path so this manager-owned service can be
            // removed without admitting a new user mutation into that epoch.
            if (_runtime == null
                || _runtime.UnregisterServiceDuringCleanup(_terunSubscriptionCatalogServiceId))
            {
                _terunSubscriptionCatalogServiceId = 0;
            }
        }

        private JToken HandleTerunSubscriptionCatalogRequest(JToken request)
        {
            var objectRequest = request as JObject;
            var requestedTopic = objectRequest?.Value<string>("topic");
            var includeDescriptor = objectRequest?.Value<bool?>("includeDescriptor") == true;
            var subscriptionPolicy = ActiveTerunSubscriptionSessionPolicy;
            var response = TerunSubscriptionCatalog.BuildResponse(
                TerunSchemaInfoRegistry.Current,
                subscriptionPolicy.SubscriptionsEnabled && IsTerunInboundAuthorized,
                ActiveTerunPublishEncoding,
                subscriptionPolicy.WebSocketEncoding,
                subscriptionPolicy.DefaultProvider.Value,
                subscriptionPolicy.TransportAdmissionRateLimitHz,
                requestedTopic,
                includeDescriptor);
            var reason = response.Value<string>("catalogUnavailableReason");
            if (reason != null && Interlocked.Exchange(ref _warnedAboutLegacyTerunCatalog, 1) == 0)
                Debug.LogWarning("[Terun] " + reason);
            return response;
        }
    }

}
