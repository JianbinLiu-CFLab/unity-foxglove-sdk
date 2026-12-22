// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 110 ROS2 For Unity external adapter sample validation.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase110Validation.
    /// </summary>
    public static partial class Phase110Validation
    {
        private static void VerifyStringSmokeBatchAcceptance()
        {
            // Migrated to Ros2SmokeBridgeAndSchemaRegistryStructuralContractTests.StringSmokeBatchAcceptanceContractsHold.
        }

        private static void VerifyStringSmokeRos2AcceptanceScript()
        {
            var script = ReadRepoText(StringSmokeRos2ScriptPath);

            // Positive checks (110-K1..K4) migrated to test_ros2_smoke_rviz_and_bridge_script_contracts.py.
            Check(!script.Contains("--no-daemon\",\n            \"--times", StringComparison.Ordinal),
                "110-K4: Python manual acceptance script publishes inbound messages without ros2 pub --no-daemon");
        }

        private static void VerifyValidationWiring()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("--phase110", StringComparison.Ordinal)
                  && registry.Contains("Phase110Validation.Validate", StringComparison.Ordinal),
                "110-L1: registry wires --phase110");
        }

        private static bool AllR2fuReferencesAreGuarded(string text, out string error)
        {
            return PhaseRos2ForUnityValidationHelpers.AllR2fuReferencesAreGuarded(text, Define, R2fuReferenceTokens, out error);
        }

        private static string FirstGuardError(params string[] errors)
        {
            return errors.FirstOrDefault(error => !string.IsNullOrEmpty(error)) ?? string.Empty;
        }

        private static IEnumerable<string> ExistingTextFilesOrSingleFile(string relativePath)
        {
            var path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(path))
                return HasTextExtension(path) ? new[] { path } : Array.Empty<string>();
            if (Directory.Exists(path))
                return TextFiles(relativePath);
            return Array.Empty<string>();
        }

        private static IEnumerable<string> TextFiles(string relativePath)
        {
            var path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!Directory.Exists(path))
                return Array.Empty<string>();

            return Directory.GetFiles(path, "*.*", SearchOption.AllDirectories)
                .Where(HasTextExtension);
        }

        private static bool IsForbiddenR2fuArtifact(string path)
        {
            return PhaseRos2ForUnityValidationHelpers.IsForbiddenR2fuArtifact(path);
        }

        private static bool IsOptionalPackageRuntimeBinary(string path)
        {
            if (IsOwnedOptionalEditorAnalyzer(path))
                return false;

            if (!path.StartsWith(OptionalPackage + "/", StringComparison.Ordinal))
                return false;

            var extension = Path.GetExtension(path);
            return extension.Equals(".dll", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".so", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".dylib", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".zip", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".unitypackage", StringComparison.OrdinalIgnoreCase)
                   || path.EndsWith("metadata_ros2cs.xml", StringComparison.OrdinalIgnoreCase)
                   || path.EndsWith("metadata_ros2_for_unity.xml", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsOwnedOptionalEditorAnalyzer(string path)
            => path.Equals(
                OptionalPackage
                + "/Editor/SourceGenerators/analyzers/dotnet/cs/"
                + "Unity2Foxglove.Ros2ForUnity.FoxRunSourceGenerator.dll",
                StringComparison.Ordinal);

        private static bool IsAllowedRuntimePackageFile(string path)
        {
            if (!path.StartsWith(RuntimePackage + "/", StringComparison.Ordinal))
                return false;

            return !path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                   && !path.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase)
                   && !path.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase);
        }

        private static bool HasTextExtension(string path)
        {
            var extension = Path.GetExtension(path);
            return extension.Equals(".cs", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".md", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".asmdef", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
                   || extension.Equals(".xml", StringComparison.OrdinalIgnoreCase);
        }

        private static bool RepoFileExists(string relativePath)
        {
            var path = Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(path);
        }

        private static string ReadRepoText(string relativePath)
        {
            var root = RepoRoot();
            var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                throw new FileNotFoundException("Missing required Phase110 file: " + relativePath, path);
            return PhaseValidationSourceHelpers.ReadRequiredRepoText(relativePath);
        }

        private static string Rel(string path)
        {
            return Path.GetRelativePath(RepoRoot(), path).Replace('\\', '/');
        }

        private static bool IsAllowedRuntimeToken(
            string path,
            string token,
            string text)
        {
            var relative = Path.GetRelativePath(RepoRoot(), path).Replace('\\', '/');
            if (relative.StartsWith(OptionalRuntimeNative, StringComparison.Ordinal))
                return true;

            return relative.Equals(
                       OptionalRuntime + "/FoxRunRos2Qos.cs",
                       StringComparison.Ordinal)
                   && token.Equals(
                       "UnityEngine",
                       StringComparison.Ordinal)
                   && text.Contains(
                       "#if UNITY_5_3_OR_NEWER",
                       StringComparison.Ordinal);
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
            _passed++;
            Console.WriteLine("[PASS] " + message);
        }

}
}
