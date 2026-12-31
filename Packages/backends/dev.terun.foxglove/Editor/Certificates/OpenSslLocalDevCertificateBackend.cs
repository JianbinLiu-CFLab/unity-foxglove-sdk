// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Certificates
// Purpose: Extracted from FoxgloveLocalDevCertificateGenerator.cs (OpenSslLocalDevCertificateBackend).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Unity.FoxgloveSDK.Editor
{
    /// <summary>Optional OpenSSL certificate backend for users who explicitly select it.</summary>
    internal sealed class OpenSslLocalDevCertificateBackend
    {
        /// <summary>Temporary RSA private key filename used only while OpenSSL exports the PFX.</summary>
        private const string PrivateKeyFileName = "unity2foxglove-local-dev.key";

        /// <summary>Temporary OpenSSL configuration filename containing SAN and certificate extension settings.</summary>
        private const string OpenSslConfigFileName = "unity2foxglove-local-dev.openssl.cnf";

        private readonly string _openSslPath;

        public OpenSslLocalDevCertificateBackend(string openSslPath)
        {
            _openSslPath = openSslPath ?? string.Empty;
        }

        public FoxgloveLocalDevCertificateResult Generate(
            FoxgloveLocalDevCertificateGenerator.GenerationContext context)
        {
            var openssl = OpenSslResolver.Resolve(_openSslPath);
            if (string.IsNullOrEmpty(openssl))
            {
                throw new FoxgloveLocalDevCertificateException(
                    FoxgloveLocalDevCertificateFailureKind.OpenSslNotFound,
                    "OpenSSL was not found. Install OpenSSL, install Git for Windows, add openssl.exe to PATH, set UNITY2FOXGLOVE_OPENSSL to an OpenSSL executable or bin directory, or choose an OpenSSL executable in the Inspector.");
            }

            try
            {
                GenerateWithOpenSsl(openssl, context);
            }
            catch (Exception ex)
            {
                throw new FoxgloveLocalDevCertificateException(
                    FoxgloveLocalDevCertificateFailureKind.OpenSslFailed,
                    $"OpenSSL generation failed: {ex.Message}",
                    ex);
            }

            return new FoxgloveLocalDevCertificateResult(
                context.OutputDirectory,
                context.PfxPath,
                context.RootCaPath,
                string.Empty);
        }

        /// <summary>Generate PEM and PFX certificate files by invoking an OpenSSL executable.</summary>
        private static void GenerateWithOpenSsl(
            string openssl,
            FoxgloveLocalDevCertificateGenerator.GenerationContext context)
        {
            var keyPath = Path.Combine(context.OutputDirectory, PrivateKeyFileName);
            var configPath = Path.Combine(context.OutputDirectory, OpenSslConfigFileName);
            WriteOpenSslConfig(configPath, context.DnsNames, context.IpAddresses);

            using (var transaction = FoxgloveCertificatePairTransaction.Begin(context.PfxPath, context.RootCaPath))
            {
                try
                {
                    var legacyArgument = RequiresLegacyPkcs12Option(openssl, context.OutputDirectory)
                        ? " -legacy"
                        : string.Empty;
                    RunTool(
                        openssl,
                        $"req -x509 -newkey rsa:{FoxgloveLocalDevCertificateGenerator.RsaKeySizeBits} -sha256 -days {FoxgloveLocalDevCertificateGenerator.ValidityDays} -nodes -keyout {Quote(keyPath)} -out {Quote(transaction.RootCaTempPath)} -config {Quote(configPath)}",
                        context.OutputDirectory);
                    RunTool(
                        openssl,
                        $"pkcs12 -export -out {Quote(transaction.PfxTempPath)} -inkey {Quote(keyPath)} -in {Quote(transaction.RootCaTempPath)} -passout pass: -keypbe PBE-SHA1-3DES -certpbe PBE-SHA1-3DES -macalg sha1{legacyArgument}",
                        context.OutputDirectory);
                    transaction.Commit();
                }
                finally
                {
                    TryDelete(keyPath);
                    TryDelete(configPath);
                }
            }
        }

        private static bool RequiresLegacyPkcs12Option(string openssl, string workingDirectory)
        {
            var psi = new ProcessStartInfo
            {
                FileName = openssl,
                Arguments = "version",
                WorkingDirectory = workingDirectory
            };

            var result = FoxgloveEditorProcessRunner.Run(psi, 10000);
            if (result.TimedOut || result.ExitCode != 0)
                return false;

            var version = (result.Stdout + " " + result.Stderr).Trim();
            return version.StartsWith("OpenSSL 3.", StringComparison.OrdinalIgnoreCase)
                   || version.IndexOf("OpenSSL 3 ", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Write a minimal OpenSSL config with local host names and IP addresses as SAN entries.</summary>
        private static void WriteOpenSslConfig(
            string configPath,
            IReadOnlyList<string> dnsNames,
            IReadOnlyList<string> ipAddresses)
        {
            var sb = new StringBuilder();
            sb.AppendLine("[req]");
            sb.AppendLine("prompt = no");
            sb.AppendLine("distinguished_name = dn");
            sb.AppendLine("x509_extensions = v3_req");
            sb.AppendLine();
            sb.AppendLine("[dn]");
            sb.AppendLine("CN = Unity2Foxglove Local Dev");
            sb.AppendLine();
            sb.AppendLine("[v3_req]");
            sb.AppendLine("basicConstraints = critical,CA:TRUE");
            sb.AppendLine("keyUsage = critical,digitalSignature,keyEncipherment,keyCertSign");
            sb.AppendLine("extendedKeyUsage = serverAuth");
            sb.AppendLine("subjectAltName = @alt_names");
            sb.AppendLine();
            sb.AppendLine("[alt_names]");

            for (var i = 0; i < dnsNames.Count; i++)
                sb.AppendLine($"DNS.{i + 1} = {dnsNames[i]}");
            for (var i = 0; i < ipAddresses.Count; i++)
                sb.AppendLine($"IP.{i + 1} = {ipAddresses[i]}");

            File.WriteAllText(configPath, sb.ToString(), Encoding.ASCII);
        }

        private const int OpenSslToolTimeoutMs = 120000;

        /// <summary>Run an external certificate tool and surface stderr/stdout when it fails.</summary>
        private static void RunTool(string executable, string arguments, string workingDirectory)
        {
            var psi = new ProcessStartInfo
            {
                FileName = executable,
                Arguments = arguments,
                WorkingDirectory = workingDirectory
            };

            var result = FoxgloveEditorProcessRunner.Run(psi, OpenSslToolTimeoutMs);
            if (result.TimedOut)
                throw new InvalidOperationException($"{Path.GetFileName(executable)} timed out after {OpenSslToolTimeoutMs} ms: {result.Stderr}{result.Stdout}");

            if (result.ExitCode != 0)
                throw new InvalidOperationException($"{Path.GetFileName(executable)} exited with code {result.ExitCode}: {result.Stderr}{result.Stdout}");
        }

        /// <summary>Quote a process argument for the simple command lines passed to local certificate tools.</summary>
        private static string Quote(string value)
        {
            return "\"" + (value ?? string.Empty).Replace("\"", "\\\"") + "\"";
        }

        /// <summary>Delete a temporary certificate generation file while suppressing cleanup-only failures.</summary>
        private static void TryDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogWarning($"[Foxglove] Could not delete temporary certificate file '{path}': {ex.Message}");
            }
        }
    }
}
