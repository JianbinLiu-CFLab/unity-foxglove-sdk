// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 139C validation for Remote Data Loader workflow documentation and smoke tooling.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// CI-safe checks for the Phase 139C Remote Data Loader workflow surface.
    /// Remote file access is intentionally validated as file serving only; it
    /// must not imply that Unity and Foxglove playback cursors are synchronized.
    /// </summary>
    public static class Phase139CValidation
    {
        private static readonly string CachedRepoRoot = ResolveRepoRoot();
        private static readonly Dictionary<string, string> SourceCache = new Dictionary<string, string>();

        private static int _passed;

        /// <summary>Runs all Phase 139C validation checks.</summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 139C: DataLoader Integration And Cursor Boundary ===");
            _passed = 0;

            VerifyManagerInspectorRemoteFileAccess();
            VerifyValidationWiring();

            Console.WriteLine($"Phase 139C: {_passed} checks passed.");
            Console.WriteLine();
        }

        private static void VerifyManagerInspectorRemoteFileAccess()
        {
            var server = PhaseValidationSourceHelpers.ReadFoxgloveManagerServerSources();
            var editor = Read("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");

            var serverRoot = CSharpSyntaxTree.ParseText(server).GetRoot();
            var startsRemoteServer = serverRoot.DescendantNodes()
                .OfType<MemberAccessExpressionSyntax>()
                .Any(access => SyntaxFactory.AreEquivalent(access, SyntaxFactory.ParseExpression("RemoteMcapHttpServer.Start")));
            var hasStopRemoteServer = serverRoot.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Any(m => string.Equals(m.Identifier.ValueText, "StopRemoteMcapFileServer", StringComparison.Ordinal));
            var hasBuildRemoteUrl = serverRoot.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .Any(m => string.Equals(m.Identifier.ValueText, "BuildRemoteMcapFileUrl", StringComparison.Ordinal));
            Check(startsRemoteServer && hasStopRemoteServer && hasBuildRemoteUrl,
                "139C-3B: manager lifecycle starts and stops the Remote files server");
            Check(!editor.Contains("Use Foxglove as Replay Timeline", StringComparison.Ordinal),
                "139C-3C: manager Inspector exposes Foxglove timeline replay controls for the direct MCAP URL");
            Check(!editor.Contains("Open Local MCAP", StringComparison.Ordinal)
                  && !editor.Contains("Copy Manifest URL", StringComparison.Ordinal),
                "139C-3C3: manager Inspector omits local-file and manifest diagnostic buttons from the product path");
            Check(!editor.Contains("FindFoxgloveCliExecutable", StringComparison.Ordinal),
                "139C-3D2: Open in Foxglove uses a remote-file deeplink instead of the data-platform CLI");
        }

        private static void VerifyValidationWiring()
        {
            var registry = Read("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("Ci(\"--phase139c\"", StringComparison.Ordinal),
                "139C-4A: registry wires --phase139c");
            Check(registry.Contains("Phase139CValidation.Validate", StringComparison.Ordinal),
                "139C-4B: registry points Phase139C at the validation entrypoint");
        }

        private static string Read(string relativePath)
        {
            if (SourceCache.TryGetValue(relativePath, out var cached))
                return cached;

            var text = File.ReadAllText(RepoPath(relativePath));
            SourceCache[relativePath] = text;
            return text;
        }

        private static string RepoPath(string relativePath)
            => Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string RepoRoot() => CachedRepoRoot;

        private static string ResolveRepoRoot()
        {
            var root = Phase16Validation.FindRepoRoot();
            if (string.IsNullOrEmpty(root))
                throw new DirectoryNotFoundException("Could not find repository root for Phase139C validation.");
            return root;
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + label);

            _passed++;
            Console.WriteLine("[PASS] " + label);
        }
    }
}
