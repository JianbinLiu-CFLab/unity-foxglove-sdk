// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 163-35 validation for demo sensor and manual smoke review boundaries.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    public static class Phase163_35Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-35: Demo Sensor and Manual Smoke Boundaries ===");
            _passed = 0;

            CoordinateConverterFloat3IsPureStatic();
            ExperimentalOpenH264RuntimeScriptsStayEditorFree();
            PhaseWiringIsPresent();

            Console.WriteLine($"Phase 163-35: {_passed} checks passed.");
        }

        private static void CoordinateConverterFloat3IsPureStatic()
        {
            var source = ReadRepoText("Packages/dev.unity2foxglove.sdk/Runtime/Sensors/CoordinateConverterFloat3.cs");
            var syntax = CSharpSyntaxTree.ParseText(
                source,
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_5_3_OR_NEWER"));
            var converter = syntax.GetRoot()
                .DescendantNodes()
                .OfType<ClassDeclarationSyntax>()
                .FirstOrDefault(candidate => candidate.Identifier.ValueText == "CoordinateConverterFloat3");

            Check(converter != null
                  && !source.Contains("[SerializeField]", StringComparison.Ordinal)
                  && !converter.Members.OfType<FieldDeclarationSyntax>().Any(),
                "163-35B: float3 coordinate converter is stateless static math");
        }

        private static void ExperimentalOpenH264RuntimeScriptsStayEditorFree()
        {
            foreach (var script in new[]
            {
                "Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbePublisher.cs",
                "Unity2Foxglove/Assets/Experimental/OpenH264/OpenH264ProbeSidecar.cs"
            })
            {
                var root = CSharpSyntaxTree.ParseText(ReadRepoText(script)).GetRoot();
                var hasUnityEditorUsing = root.DescendantNodes()
                    .OfType<UsingDirectiveSyntax>()
                    .Any(u => u.Name != null
                        && (string.Equals(u.Name.ToString(), "UnityEditor", StringComparison.Ordinal)
                            || u.Name.ToString().StartsWith("UnityEditor.", StringComparison.Ordinal)));
                var hasUnityEditorIdent = root.DescendantNodes()
                    .OfType<IdentifierNameSyntax>()
                    .Any(id => string.Equals(id.Identifier.ValueText, "UnityEditor", StringComparison.Ordinal));
                Check(!hasUnityEditorUsing && !hasUnityEditorIdent,
                    "163-35C: " + script + " has no runtime UnityEditor dependency");
            }
        }

        private static void PhaseWiringIsPresent()
        {
            var registry = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");

            Check(registry.Contains("Ci(\"--phase163-35\", \"Phase 163-35: validation for demo sensor and manual smoke review boundaries\", Phase163_35Validation.Validate", StringComparison.Ordinal),
                "163-35H: validation registry exposes --phase163-35");
        }

        private static string ReadRepoText(string relativePath) => File.ReadAllText(RepoPath(relativePath));

        private static string RepoPath(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new DirectoryNotFoundException("Could not find repository root.");

            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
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
