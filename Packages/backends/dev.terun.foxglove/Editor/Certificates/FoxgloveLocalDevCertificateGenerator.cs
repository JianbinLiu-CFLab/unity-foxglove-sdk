// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Certificates
// Purpose: Generate local-development WSS certificates for the
// FoxgloveManager Inspector without importing trust into the OS.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using UnityEngine;

namespace Unity.FoxgloveSDK.Editor
{
    /// <summary>
    /// Generates self-signed local-development certificates for WSS smoke tests.
    /// The generated private key stays under the ignored <c>UserSettings</c>
    /// directory and must not be treated as production trust material.
    /// </summary>
    internal static class FoxgloveLocalDevCertificateGenerator
    {
        /// <summary>RSA key size used for local-development certificates.</summary>
        internal const int RsaKeySizeBits = 2048;

        /// <summary>Certificate validity window in days for local-development WSS smoke tests.</summary>
        internal const int ValidityDays = 365;

        /// <summary>Project-relative ignored directory for generated local certificates.</summary>
        internal const string RelativeCertificateDirectory = "UserSettings/Unity2Foxglove/Certificates";

        /// <summary>PFX filename used for the generated server certificate and private key.</summary>
        internal const string PfxFileName = "unity2foxglove-local-dev.pfx";

        /// <summary>Public certificate filename users can import into a trust store after manual fingerprint verification.</summary>
        internal const string RootCaFileName = "unity2foxglove-local-dev-root.crt";

        /// <summary>Generate a local-development WSS certificate with the default built-in backend.</summary>
        public static FoxgloveLocalDevCertificateResult Generate(string host)
        {
            return Generate(host, FoxgloveLocalDevCertificateOptions.BuiltIn);
        }

        /// <summary>Generate a local-development WSS certificate with the requested backend.</summary>
        public static FoxgloveLocalDevCertificateResult Generate(
            string host,
            FoxgloveLocalDevCertificateOptions options)
        {
            var context = CreateContext(host);
            switch (options.Backend)
            {
                case FoxgloveLocalDevCertificateBackend.BuiltIn:
                    return GenerateWithBuiltIn(context);
                case FoxgloveLocalDevCertificateBackend.OpenSsl:
                    return new OpenSslLocalDevCertificateBackend(options.OpenSslPath).Generate(context);
                default:
                    throw new FoxgloveLocalDevCertificateException(
                        FoxgloveLocalDevCertificateFailureKind.Unknown,
                        $"Unsupported local certificate backend: {options.Backend}");
            }
        }

        internal static bool IsBuiltInUnavailableException(Exception ex)
        {
            return ex is PlatformNotSupportedException
                   || ex is NotSupportedException
                   || ex is CryptographicException
                   || ex is TypeLoadException
                   || ex is MissingMethodException
                   || (ex is TargetInvocationException
                       && ex.InnerException != null
                       && IsBuiltInUnavailableException(ex.InnerException))
                   || (ex is TypeInitializationException
                       && ex.InnerException != null
                       && IsBuiltInUnavailableException(ex.InnerException));
        }

        internal static FoxgloveLocalDevCertificateException CreateBuiltInUnavailableException(Exception ex)
        {
            return new FoxgloveLocalDevCertificateException(
                FoxgloveLocalDevCertificateFailureKind.BuiltInUnavailable,
                $"Built-in certificate generation is not available in this Unity/Mono profile: {ex.Message}",
                ex);
        }

        private static FoxgloveLocalDevCertificateResult GenerateWithBuiltIn(GenerationContext context)
        {
            try
            {
                return new BuiltInLocalDevCertificateBackend().Generate(context);
            }
            catch (Exception ex) when (IsBuiltInUnavailableException(ex))
            {
                throw CreateBuiltInUnavailableException(ex);
            }
        }

        private static GenerationContext CreateContext(string host)
        {
            var outputDirectory = Path.Combine(ProjectRoot, RelativeCertificateDirectory);
            Directory.CreateDirectory(outputDirectory);

            return new GenerationContext(
                outputDirectory,
                Path.Combine(outputDirectory, PfxFileName),
                Path.Combine(outputDirectory, RootCaFileName),
                BuildDnsNames(host),
                BuildIpAddresses(host));
        }

        /// <summary>Absolute Unity project root derived from <see cref="Application.dataPath"/>.</summary>
        private static string ProjectRoot =>
            Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        /// <summary>Build DNS SAN names for the generated local-development certificate.</summary>
        private static IReadOnlyList<string> BuildDnsNames(string host)
        {
            var names = new List<string> { "localhost" };
            if (!string.IsNullOrWhiteSpace(host)
                && !IPAddress.TryParse(host, out _)
                && !string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                var trimmed = host.Trim();
                if (!IsSafeDnsName(trimmed))
                    throw new ArgumentException(
                        "Certificate DNS SAN host must contain only letters, digits, dots, or hyphens: " + trimmed,
                        nameof(host));
                names.Add(trimmed);
            }

            return names;
        }

        private static bool IsSafeDnsName(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 253)
                return false;

            var labelLength = 0;
            var labelStart = 0;
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c == '.')
                {
                    if (labelLength == 0 || value[labelStart] == '-' || value[i - 1] == '-')
                        return false;
                    labelLength = 0;
                    labelStart = i + 1;
                    continue;
                }

                var allowed = (c >= 'A' && c <= 'Z')
                              || (c >= 'a' && c <= 'z')
                              || (c >= '0' && c <= '9')
                              || c == '-';
                if (!allowed)
                    return false;

                labelLength++;
                if (labelLength > 63)
                    return false;
            }

            return labelLength > 0 && value[labelStart] != '-' && value[value.Length - 1] != '-';
        }

        /// <summary>Build IP SAN addresses for the generated local-development certificate.</summary>
        private static IReadOnlyList<string> BuildIpAddresses(string host)
        {
            var addresses = new List<string> { IPAddress.Loopback.ToString() };
            if (!string.IsNullOrWhiteSpace(host)
                && IPAddress.TryParse(host, out var parsed)
                && !addresses.Contains(parsed.ToString()))
            {
                addresses.Add(parsed.ToString());
            }

            return addresses;
        }

        internal readonly struct GenerationContext
        {
            public GenerationContext(
                string outputDirectory,
                string pfxPath,
                string rootCaPath,
                IReadOnlyList<string> dnsNames,
                IReadOnlyList<string> ipAddresses)
            {
                OutputDirectory = outputDirectory;
                PfxPath = pfxPath;
                RootCaPath = rootCaPath;
                DnsNames = dnsNames;
                IpAddresses = ipAddresses;
            }

            public string OutputDirectory { get; }
            public string PfxPath { get; }
            public string RootCaPath { get; }
            public IReadOnlyList<string> DnsNames { get; }
            public IReadOnlyList<string> IpAddresses { get; }
        }
    }
}
