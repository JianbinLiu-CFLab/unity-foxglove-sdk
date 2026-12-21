// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 109 ROS2 For Unity bidirectional string smoke boundary validation.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validation type for Phase109Validation.
    /// </summary>
    public static class Phase109Validation
    {
        private const string Define = "UNITY2FOXGLOVE_ROS2_FOR_UNITY";
        private const string OptionalPackage = "Packages/dev.unity2foxglove.ros2forunity";
        private const string OptionalRuntime = OptionalPackage + "/Runtime";
        private const string OptionalRuntimeNative = OptionalRuntime + "/Native";
        private const string ManualAcceptance = "Unity2Foxglove/Assets/Scripts/ManualAcceptance";
        private const string FactoryPath = ManualAcceptance + "/Phase109Ros2ForUnityContextFactory.cs";
        private const string ContextPath = ManualAcceptance + "/Phase109Ros2ForUnityContext.cs";
        private const string SmokePath = ManualAcceptance + "/Phase109Ros2ForUnityStringSmoke.cs";
        private const string OutTopic = "/unity2foxglove/phase109/out";
        private const string InTopic = "/unity2foxglove/phase109/in";

        private static int _passed;

        /// <summary>
        /// Validation method for Validate.
        /// </summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 109: ROS2 For Unity Bidirectional Topic Smoke ===");
            _passed = 0;

            VerifyFacadeBoundary();
            VerifyManualAdapter();
            VerifySmokeComponent();
            VerifyPackageBoundaries();
            VerifyValidationWiring();
            VerifyDocsBoundary();
            VerifyTrackedAssetBoundary();

            Console.WriteLine($"Phase 109: {_passed} checks passed.");
        }

        private static void VerifyFacadeBoundary()
        {
            var factory = ReadRepoText(OptionalRuntime + "/Unity2FoxgloveRos2ContextFactory.cs");
            Check(!factory.Contains("GameObject", StringComparison.Ordinal)
                  && !factory.Contains("UnityEngine", StringComparison.Ordinal),
                "109-B1: optional package factory remains host-agnostic");
        }

        private static void VerifyManualAdapter()
        {
            foreach (var path in new[] { FactoryPath, ContextPath })
                Check(RepoFileExists(path), "109-C1: manual adapter file exists: " + path);

            var factory = ReadRepoText(FactoryPath);
            var context = ReadRepoText(ContextPath);
            var combined = factory + "\n" + context;

            var factoryGuarded = AllR2fuReferencesAreGuarded(factory, out var factoryGuardError);
            var contextGuarded = AllR2fuReferencesAreGuarded(context, out var contextGuardError);
            Check(factoryGuarded && contextGuarded,
                "109-C4: manual adapter R2FU references stay inside compile guard"
                + FirstGuardError(factoryGuardError, contextGuardError));
            Check(!combined.Contains("SpinOnce", StringComparison.Ordinal)
                  && !combined.Contains("QualityOfServiceProfile", StringComparison.Ordinal),
                "109-C8: manual adapter does not manually spin or construct QoS");
        }

        private static void VerifySmokeComponent()
        {
            Check(RepoFileExists(SmokePath), "109-D1: manual string smoke component exists");
            var text = ReadRepoText(SmokePath);

            var smokeGuarded = AllR2fuReferencesAreGuarded(text, out var smokeGuardError);
            Check(smokeGuarded,
                "109-D6: smoke component guards R2FU references behind the scripting define" + smokeGuardError);
        }

        private static void VerifyPackageBoundaries()
        {
            var coreProductionFiles = new[]
            {
                "Packages/dev.unity2foxglove.sdk/Runtime",
                "Packages/dev.unity2foxglove.sdk/Editor",
                "Packages/dev.unity2foxglove.sdk/Samples~",
                "Packages/dev.unity2foxglove.sdk/package.json"
            };

            var coreHits = coreProductionFiles
                .SelectMany(ExistingTextFilesOrSingleFile)
                .Where(path => Path.GetExtension(path).Equals(".cs", StringComparison.OrdinalIgnoreCase))
                .SelectMany(path =>
                {
                    var text = File.ReadAllText(path);
                    var forbidden = PhaseRos2ForUnityValidationHelpers.FindHardR2fuCSharpIdentifiers(text, CoreProductionForbiddenTokens());
                    return forbidden
                        .Select(token => Rel(path) + " -> " + token);
                })
                .ToList();

            Check(coreHits.Count == 0,
                "109-E1: core SDK production surface has no hard R2FU dependency"
                + (coreHits.Count == 0 ? string.Empty : " (" + string.Join(", ", coreHits) + ")"));
        }

        private static void VerifyValidationWiring()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("--phase109", StringComparison.Ordinal)
                  && registry.Contains("Phase109Validation.Validate", StringComparison.Ordinal),
                "109-F1: registry wires --phase109");
        }

        private static void VerifyDocsBoundary()
        {
            var readme = ReadRepoText(OptionalPackage + "/README.md");
            Check(readme.Contains("External Adapter Sample", StringComparison.Ordinal)
                  && readme.Contains("std_msgs/msg/String", StringComparison.Ordinal)
                  && readme.Contains("not bundled", StringComparison.OrdinalIgnoreCase)
                  && readme.Contains("dev.unity2foxglove.ros2forunity.runtime.jazzy.win64", StringComparison.Ordinal),
                "109-G1: optional package README documents the external adapter string smoke boundary");
        }

        private static void VerifyTrackedAssetBoundary()
        {
            var forbiddenTracked = PhaseRos2ForUnityValidationHelpers.GitLsFiles(RepoRoot())
                .Where(path => path.StartsWith("Unity2Foxglove/Assets/Ros2ForUnity", StringComparison.Ordinal)
                               || IsForbiddenR2fuArtifact(path)
                               || IsOptionalPackageRuntimeBinary(path))
                .ToList();

            Check(forbiddenTracked.Count == 0,
                "109-H1: tracked files contain no R2FU assets, packages, metadata, or optional runtime binaries"
                + (forbiddenTracked.Count == 0 ? string.Empty : " (" + string.Join(", ", forbiddenTracked) + ")"));
        }

        private static IEnumerable<string> CoreProductionForbiddenTokens()
        {
            return new[]
            {
                "using ROS2;",
                "ROS2UnityComponent",
                "ROS2Node",
                "std_msgs.msg",
                "Ros2ForUnity"
            };
        }

        private static bool AllR2fuReferencesAreGuarded(string text, out string error)
        {
            var tokens = new[]
            {
                "using ROS2;",
                "ROS2UnityComponent",
                "ROS2Node",
                "IPublisher<",
                "ISubscription<",
                "std_msgs"
            };

            return PhaseRos2ForUnityValidationHelpers.AllR2fuReferencesAreGuarded(text, Define, tokens, out error);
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
            return PhaseRos2ForUnityValidationHelpers.IsForbiddenR2fuArtifact(
                path,
                "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64");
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
                throw new FileNotFoundException("Missing required Phase109 file: " + relativePath, path);
            return File.ReadAllText(path);
        }

        private static string Rel(string path)
        {
            return Path.GetRelativePath(RepoRoot(), path).Replace('\\', '/');
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
            _passed++;
            Console.WriteLine("[PASS] " + message);
        }

        private static string RepoRoot()
        {
            var root = Phase16Validation.FindRepoRoot();
            if (string.IsNullOrEmpty(root))
                throw new DirectoryNotFoundException("Could not find repository root for Phase109 validation.");
            return root;
        }
    }
}
