// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Ros2ForUnity.Native/Terun
// Purpose: R2FU-local routing projection from neutral Terun Provider IDs.

using System;
using Terun;
using Unity.FoxgloveSDK.Components;

namespace Unity2Foxglove.Ros2ForUnity.Native
{
    [Flags]
    public enum TerunRos2RouteEndpoint
    {
        WebSocket = 1 << 0,
        R2fu = 1 << 1
    }

    public enum TerunRos2RouteDiagnosticCode
    {
        None = 0,
        InvalidMode = 1,
        SourceNotAllowed = 2,
        TargetsNotAllowed = 3,
        InvalidSource = 4,
        InvalidTargets = 5,
        EncodingRequiresWebSocket = 6,
        QosRequiresR2fu = 7
    }

    public readonly struct TerunRos2ResolvedRoute
    {
        internal TerunRos2ResolvedRoute(
            TerunFlow mode,
            TerunRos2RouteEndpoint source,
            TerunRos2RouteEndpoint targets)
        {
            Mode = mode;
            Source = source;
            Targets = targets;
        }

        public TerunFlow Mode { get; }
        public TerunRos2RouteEndpoint Source { get; }
        public TerunRos2RouteEndpoint Targets { get; }
    }

    public readonly struct TerunRos2RouteResolution
    {
        internal TerunRos2RouteResolution(
            bool success,
            TerunRos2ResolvedRoute route,
            TerunRos2RouteDiagnosticCode diagnosticCode,
            string diagnosticMessage)
        {
            Success = success;
            Route = route;
            DiagnosticCode = diagnosticCode;
            DiagnosticMessage = diagnosticMessage ?? string.Empty;
        }

        public bool Success { get; }
        public TerunRos2ResolvedRoute Route { get; }
        public TerunRos2RouteDiagnosticCode DiagnosticCode { get; }
        public string DiagnosticMessage { get; }
    }

    public static class TerunRos2RouteResolver
    {
        private const TerunRos2RouteEndpoint AllPublishTargets =
            TerunRos2RouteEndpoint.WebSocket
            | TerunRos2RouteEndpoint.R2fu;

        public static TerunRos2RouteResolution Resolve(
            TerunFlow mode,
            TerunRos2RouteEndpoint declaredSource,
            bool hasExplicitSource,
            TerunRos2RouteEndpoint declaredTargets,
            bool hasExplicitTargets,
            TerunRos2RouteEndpoint defaultSource,
            TerunRos2RouteEndpoint defaultTargets,
            bool hasExplicitWebSocketEncoding = false,
            bool hasExplicitQos = false)
        {
            var publishes =
                mode == TerunFlow.Publish
                || mode == TerunFlow.PublishAndSubscribe;
            var subscribes =
                mode == TerunFlow.Subscribe
                || mode == TerunFlow.PublishAndSubscribe;
            if (!publishes && !subscribes)
            {
                return Failure(
                    mode,
                    TerunRos2RouteDiagnosticCode.InvalidMode,
                    "Terun mode must be Publish, Subscribe, or PublishAndSubscribe.");
            }
            if (!subscribes && hasExplicitSource)
            {
                return Failure(
                    mode,
                    TerunRos2RouteDiagnosticCode.SourceNotAllowed,
                    "A subscribe Provider is valid only for a subscribe direction.");
            }
            if (!publishes && hasExplicitTargets)
            {
                return Failure(
                    mode,
                    TerunRos2RouteDiagnosticCode.TargetsNotAllowed,
                    "Publish Providers are valid only for a publish direction.");
            }

            var source = (TerunRos2RouteEndpoint)0;
            if (subscribes)
            {
                source = hasExplicitSource
                    ? declaredSource
                    : defaultSource;
                if (source != TerunRos2RouteEndpoint.WebSocket
                    && source != TerunRos2RouteEndpoint.R2fu)
                {
                    return Failure(
                        mode,
                        TerunRos2RouteDiagnosticCode.InvalidSource,
                        "The subscribe route must select exactly one known Provider.");
                }
            }

            var targets = (TerunRos2RouteEndpoint)0;
            if (publishes)
            {
                targets = hasExplicitTargets
                    ? declaredTargets
                    : defaultTargets;
                if (targets == 0
                    || (targets & ~AllPublishTargets) != 0)
                {
                    return Failure(
                        mode,
                        TerunRos2RouteDiagnosticCode.InvalidTargets,
                        "The publish route must select a non-empty set of known Providers.");
                }
            }

            var hasWebSocketDirection =
                source == TerunRos2RouteEndpoint.WebSocket
                || (targets & TerunRos2RouteEndpoint.WebSocket) != 0;
            if (hasExplicitWebSocketEncoding && !hasWebSocketDirection)
            {
                return Failure(
                    mode,
                    TerunRos2RouteDiagnosticCode.EncodingRequiresWebSocket,
                    "Terun Encoding requires a WebSocket direction.");
            }

            var hasR2fuDirection =
                source == TerunRos2RouteEndpoint.R2fu
                || (targets & TerunRos2RouteEndpoint.R2fu) != 0;
            if (hasExplicitQos && !hasR2fuDirection)
            {
                return Failure(
                    mode,
                    TerunRos2RouteDiagnosticCode.QosRequiresR2fu,
                    "R2FU QoS requires an R2FU direction.");
            }

            return new TerunRos2RouteResolution(
                true,
                new TerunRos2ResolvedRoute(mode, source, targets),
                TerunRos2RouteDiagnosticCode.None,
                string.Empty);
        }

        public static TerunRos2RouteEndpoint FromSubscribeProvider(
            TerunTransportId providerId)
            => providerId
               == new TerunTransportId(
                   TerunRos2TransportProvider.IdValue)
                ? TerunRos2RouteEndpoint.R2fu
                : TerunRos2RouteEndpoint.WebSocket;

        public static TerunRos2RouteEndpoint FromPublishProviders(
            System.Collections.Generic.IReadOnlyList<
                TerunTransportId> providerIds)
        {
            var result = (TerunRos2RouteEndpoint)0;
            if (providerIds != null)
            {
                for (var i = 0; i < providerIds.Count; i++)
                {
                    result |= providerIds[i]
                              == new TerunTransportId(
                                  TerunRos2TransportProvider
                                      .IdValue)
                        ? TerunRos2RouteEndpoint.R2fu
                        : TerunRos2RouteEndpoint.WebSocket;
                }
            }

            return result;
        }

        private static TerunRos2RouteResolution Failure(
            TerunFlow mode,
            TerunRos2RouteDiagnosticCode diagnosticCode,
            string diagnosticMessage)
            => new TerunRos2RouteResolution(
                false,
                new TerunRos2ResolvedRoute(mode, 0, 0),
                diagnosticCode,
                diagnosticMessage);
    }
}
