// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Runtime/IO/Mcap/Remote
// Purpose: Configuration for the embedded Remote Data Loader HTTP backend.

using System;
using System.Collections.Generic;
using System.Net;

namespace Unity.FoxgloveSDK.IO
{
    /// <summary>Options for serving one local MCAP file through the Remote Data Loader HTTP contract.</summary>
    public sealed class RemoteMcapHttpOptions
    {
        /// <summary>
        /// Host used by the embedded HTTP listener. The default loopback host needs no
        /// extra setup; a non-loopback host may require a Windows http.sys URL ACL.
        /// </summary>
        public string Host = "127.0.0.1";

        /// <summary>
        /// TCP port used by the embedded HTTP listener. Must be set to a value in
        /// [1, 65535] before starting the server; there is no safe default because
        /// callers must choose a port that matches their local workflow.
        /// </summary>
        public int Port;

        /// <summary>Absolute or caller-resolved path to the MCAP file served by this backend.</summary>
        public string McapPath = string.Empty;

        /// <summary>Stable source id advertised in the manifest and accepted as recordingId/sourceId.</summary>
        public string SourceId = "local-mcap";

        /// <summary>Display name advertised in the Remote Data Loader manifest.</summary>
        public string ManifestName = "Unity2Foxglove MCAP";

        /// <summary>
        /// Bearer token required for every non-loopback bind and optional for trusted
        /// local workflows. Precedence with CORS options:
        /// 1. When <see cref="AllowedBrowserOrigins"/> is non-null (including an empty collection),
        ///    it takes precedence: requests carrying an Origin header outside the allowlist are
        ///    rejected with 403 Forbidden (even if a bearer token is configured), while matching
        ///    origins receive reflected CORS headers.
        /// 2. When <see cref="RequiredBearerToken"/> is non-empty, every non-OPTIONS request must
        ///    present a matching Authorization Bearer token (otherwise 401 Unauthorized).
        /// 3. When <see cref="AllowedBrowserOrigins"/> is null and <see cref="RequiredBearerToken"/>
        ///    is empty, <see cref="RequireTrustedOriginWhenTokenless"/>=true rejects browser-origin
        ///    requests with 403 Forbidden, while <c>false</c> preserves legacy wildcard CORS so
        ///    browser origins can read the served loopback MCAP. Non-browser local clients that omit
        ///    Origin are unaffected by CORS.
        /// </summary>
        public string RequiredBearerToken = string.Empty;

        /// <summary>
        /// Explicit browser Origin allowlist.
        /// Null: no explicit allowlist is configured; the tokenless-origin policy applies.
        /// Empty collection: deny all browser origins.
        /// Non-empty collection: permit only listed origins.
        /// Requests without an Origin header remain subject to the normal authentication policy.
        /// </summary>
        public IReadOnlyCollection<string> AllowedBrowserOrigins;

        /// <summary>
        /// Applies when <see cref="AllowedBrowserOrigins"/> is null and no bearer token is required.
        /// When true, browser-origin requests are rejected with 403 Forbidden.
        /// When false, legacy wildcard CORS is preserved.
        /// An explicitly configured allowlist, including an empty collection, takes precedence.
        /// </summary>
        public bool RequireTrustedOriginWhenTokenless;

        /// <summary>Maximum MCAP response size buffered in memory before the request is rejected.</summary>
        public long MaxInMemoryDataBytes = RemoteMcapDataSourcePrototype.DefaultMaxInMemoryDataBytes;

        /// <summary>
        /// Trusted recording-generation callback. When set, its value is the authoritative
        /// source version and avoids hashing the file on unchanged-generation checks.
        /// When unset, source identity uses a full content hash.
        /// </summary>
        public Func<string> GenerationVersionProvider;

        /// <summary>Returns the normalized listener base URL used by <see cref="RemoteMcapHttpServer"/>.</summary>
        public string BaseUrl
        {
            get
            {
                var host = NormalizeHost(Host);
                if (IPAddress.TryParse(host, out var address)
                    && address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
                {
                    host = "[" + host + "]";
                }

                return "http://" + host + ":" + Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        /// <summary>Builds a normalized browser origin allowlist for Remote MCAP CORS policy.</summary>
        internal static List<string> BuildAllowedOrigins(bool allowHostedFoxgloveWeb, IReadOnlyList<string> configured)
        {
            var origins = new List<string>();
            if (allowHostedFoxgloveWeb)
                origins.Add("https://app.foxglove.dev");
            if (configured != null)
            {
                for (var i = 0; i < configured.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(configured[i]))
                        origins.Add(configured[i].Trim());
                }
            }
            return origins;
        }

        /// <summary>Builds a stable comparison key for the active browser origin allowlist policy.</summary>
        internal static string BuildAllowedOriginsPolicyKey(bool allowHostedFoxgloveWeb, IReadOnlyList<string> configured)
        {
            var origins = BuildAllowedOrigins(allowHostedFoxgloveWeb, configured);
            if (origins.Count == 0)
                return string.Empty;
            origins.Sort(StringComparer.OrdinalIgnoreCase);
            return string.Join("\n", origins);
        }

        /// <summary>Returns whether a configured listener host is strictly loopback.</summary>
        internal static bool IsLoopbackHost(string host)
        {
            var normalized = NormalizeHost(host);
            if (!IPAddress.TryParse(normalized, out var address))
                return false;
            if (address.IsIPv4MappedToIPv6)
                address = address.MapToIPv4();
            return IPAddress.IsLoopback(address);
        }

        private static string NormalizeHost(string host)
        {
            var normalized = string.IsNullOrWhiteSpace(host)
                ? "127.0.0.1"
                : host.Trim();
            if (normalized.Length > 2
                && normalized[0] == '['
                && normalized[normalized.Length - 1] == ']')
            {
                normalized = normalized.Substring(1, normalized.Length - 2);
            }

            return normalized;
        }

        /// <summary>Relative data route advertised by the manifest for this source.</summary>
        internal string DataRoute
        {
            get
            {
                return "/v1/data?recordingId=" + Uri.EscapeDataString(
                    string.IsNullOrEmpty(SourceId) ? "local-mcap" : SourceId);
            }
        }

        /// <summary>Relative direct-file route accepted by Foxglove's stock Remote files dialog.</summary>
        internal string DirectFileRoute
        {
            get
            {
                return "/v1/files/" + Uri.EscapeDataString(
                    string.IsNullOrEmpty(SourceId) ? "local-mcap" : SourceId) + ".mcap";
            }
        }
    }
}
