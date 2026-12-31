// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Editor/Certificates
// Purpose: Extracted from FoxgloveLocalDevCertificateGenerator.cs (OpenSslResolver).

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Unity.FoxgloveSDK.Editor
{
    /// <summary>Resolve an explicitly selected or already installed OpenSSL executable.</summary>
    internal static class OpenSslResolver
    {
        internal const string EnvironmentVariableName = "UNITY2FOXGLOVE_OPENSSL";
        private const string WindowsOpenSslExecutableName = "openssl.exe";
        private const string OpenSslExecutableName = "openssl";

        public static string Resolve(string explicitPath = "")
        {
            foreach (var candidate in EnumerateCandidates(explicitPath))
            {
                var resolved = ResolveCandidate(candidate);
                if (!string.IsNullOrEmpty(resolved))
                    return resolved;
            }

            return null;
        }

        public static bool TryResolve(out string openssl, string explicitPath = "")
        {
            openssl = Resolve(explicitPath);
            return !string.IsNullOrEmpty(openssl);
        }

        private static IEnumerable<string> EnumerateCandidates(string explicitPath)
        {
            if (!string.IsNullOrWhiteSpace(explicitPath))
                yield return explicitPath;

            var env = Environment.GetEnvironmentVariable(EnvironmentVariableName);
            if (!string.IsNullOrWhiteSpace(env))
                yield return env;

            var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (var directory in path.Split(Path.PathSeparator))
            {
                if (!string.IsNullOrWhiteSpace(directory))
                    yield return Path.Combine(directory.Trim(), PlatformExecutableName);
            }

            foreach (var commonPath in CommonInstallPaths())
                yield return commonPath;
        }

        private static string ResolveCandidate(string candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate))
                return null;

            var trimmed = candidate.Trim().Trim('"');
            if (Directory.Exists(trimmed))
            {
                var executable = Path.Combine(trimmed, PlatformExecutableName);
                return File.Exists(executable) ? executable : null;
            }

            return File.Exists(trimmed) ? trimmed : null;
        }

        private static string PlatformExecutableName =>
            Application.platform == RuntimePlatform.WindowsEditor
                ? WindowsOpenSslExecutableName
                : OpenSslExecutableName;

        private static IEnumerable<string> CommonInstallPaths()
        {
            if (Application.platform == RuntimePlatform.WindowsEditor)
            {
                yield return @"C:\Program Files\Git\usr\bin\openssl.exe";
                yield return @"C:\Program Files\Git\mingw64\bin\openssl.exe";
                yield return @"C:\Program Files\OpenSSL-Win64\bin\openssl.exe";
                yield return @"C:\Program Files\OpenSSL-Win32\bin\openssl.exe";
                yield return @"C:\Program Files (x86)\OpenSSL-Win32\bin\openssl.exe";
                yield break;
            }

            yield return "/usr/bin/openssl";
            yield return "/usr/local/bin/openssl";
            yield return "/opt/homebrew/bin/openssl";
        }
    }
}
