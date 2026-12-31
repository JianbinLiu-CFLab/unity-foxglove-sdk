// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Certificates
// Purpose: Extracted from FoxgloveLocalDevCertificateGenerator.cs (FoxgloveLocalDevCertificateBackend, FoxgloveLocalDevCertificateFailureKind, FoxgloveLocalDevCertificateOptions, FoxgloveLocalDevCertificateException, FoxgloveLocalDevCertificateResult).

using System;
using System.Security.Cryptography;
using UnityEngine;

namespace Unity.FoxgloveSDK.Editor
{
    /// <summary>Certificate generation backend used by the Inspector utility.</summary>
    internal enum FoxgloveLocalDevCertificateBackend
    {
        /// <summary>Use Unity/Mono's built-in certificate APIs. This is the default user path.</summary>
        BuiltIn = 0,
        /// <summary>Use an explicitly selected or already installed OpenSSL executable.</summary>
        OpenSsl = 1
    }

    /// <summary>Failure category for local-development certificate generation.</summary>
    internal enum FoxgloveLocalDevCertificateFailureKind
    {
        BuiltInUnavailable,
        OpenSslNotFound,
        OpenSslFailed,
        Unknown
    }

    /// <summary>Options for the local-development certificate generator.</summary>
    internal readonly struct FoxgloveLocalDevCertificateOptions
    {
        public FoxgloveLocalDevCertificateOptions(
            FoxgloveLocalDevCertificateBackend backend,
            string openSslPath = "")
        {
            Backend = backend;
            OpenSslPath = openSslPath ?? string.Empty;
        }

        public FoxgloveLocalDevCertificateBackend Backend { get; }
        public string OpenSslPath { get; }

        public static FoxgloveLocalDevCertificateOptions BuiltIn =>
            new FoxgloveLocalDevCertificateOptions(FoxgloveLocalDevCertificateBackend.BuiltIn);

        public static FoxgloveLocalDevCertificateOptions OpenSsl(string openSslPath) =>
            new FoxgloveLocalDevCertificateOptions(FoxgloveLocalDevCertificateBackend.OpenSsl, openSslPath);
    }

    /// <summary>Exception type with UI-friendly failure categorization.</summary>
    internal sealed class FoxgloveLocalDevCertificateException : InvalidOperationException
    {
        public FoxgloveLocalDevCertificateException(
            FoxgloveLocalDevCertificateFailureKind kind,
            string message,
            Exception innerException = null)
            : base(message, innerException)
        {
            Kind = kind;
        }

        public FoxgloveLocalDevCertificateFailureKind Kind { get; }
    }

    /// <summary>Result paths produced by the local-development certificate generator.</summary>
    internal readonly struct FoxgloveLocalDevCertificateResult
    {
        /// <summary>Absolute output directory containing generated certificate files.</summary>
        public string DirectoryPath { get; }

        /// <summary>Absolute PFX path containing the server certificate and private key.</summary>
        public string PfxPath { get; }

        /// <summary>Absolute public certificate path for manual trust import.</summary>
        public string RootCaPath { get; }

        /// <summary>PFX password. Empty for generated local-development certificates.</summary>
        public string CertificatePassword { get; }

        /// <summary>Create a result object describing the generated certificate files.</summary>
        public FoxgloveLocalDevCertificateResult(
            string directoryPath,
            string pfxPath,
            string rootCaPath,
            string certificatePassword)
        {
            DirectoryPath = directoryPath;
            PfxPath = pfxPath;
            RootCaPath = rootCaPath;
            CertificatePassword = certificatePassword;
        }
    }
}
