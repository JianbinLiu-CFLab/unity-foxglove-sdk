// Copyright (c) 2026 Jianbin Liu and Unity2Rerun contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/Transport/Grpc
// Purpose: Creates the HTTP handler that carries live gRPC traffic.

#nullable enable

using System;
using System.Net.Http;

namespace Unity.RerunSDK.Transport.Grpc
{
    /// <summary>
    /// Selects an HTTP/2 handler for the current runtime.
    /// </summary>
    internal static class RerunGrpcHttpHandler
    {
        private const string Http2HandlerType = "Cysharp.Net.Http.YetAnotherHttpHandler";

        /// <summary>
        /// Explains why this project cannot open a live connection, or returns null when it can.
        /// </summary>
        internal static string? MissingReason(RerunGrpcEndpoint endpoint, string? certificatePin)
        {
#if UNITY_5_3_OR_NEWER
            if (!UsesPinnedTls(endpoint, certificatePin) && FindLoadedType(Http2HandlerType) == null)
                return "Live output needs YetAnotherHttpHandler, which this project does not have. "
                    + "Add the two packages listed in the manual (Prerequisites), then start again.";
#endif
            return null;
        }

        internal static HttpMessageHandler For(RerunGrpcEndpoint endpoint, string? certificatePin)
        {
#if UNITY_5_3_OR_NEWER
            if (!UsesPinnedTls(endpoint, certificatePin))
                return Http2Handler()
                    ?? throw new InvalidOperationException(MissingReason(endpoint, certificatePin));

            return new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback =
                    (_, cert, _, _) => RerunGrpcViewerProbe.VerifyCertificatePin(cert, certificatePin)
            };
#else
            var handler = new SocketsHttpHandler { EnableMultipleHttp2Connections = true };
            if (UsesPinnedTls(endpoint, certificatePin))
                handler.SslOptions.RemoteCertificateValidationCallback =
                    (_, cert, _, _) => RerunGrpcViewerProbe.VerifyCertificatePin(cert, certificatePin);
            return handler;
#endif
        }

        internal static HttpMessageHandler? Http2Handler()
        {
            var type = FindLoadedType(Http2HandlerType);
            if (type == null || !typeof(HttpMessageHandler).IsAssignableFrom(type))
                return null;
            var handler = (HttpMessageHandler)Activator.CreateInstance(type)!;
            type.GetProperty("Http2Only")?.SetValue(handler, true);
            return handler;
        }

        private static bool UsesPinnedTls(RerunGrpcEndpoint endpoint, string? certificatePin)
            => endpoint.IsSecure && !string.IsNullOrWhiteSpace(certificatePin);

        private static Type? FindLoadedType(string fullName)
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var type = assembly.GetType(fullName, throwOnError: false);
                if (type != null)
                    return type;
            }
            return null;
        }
    }
}
