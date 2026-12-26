// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 56 regression coverage for Terun source-generation
// identity, generated identifier escaping, localized docs drift, and
// analyzer release tracking.

using System;
using System.Collections.Generic;
using System.IO;
using Unity.FoxgloveSDK.Editor;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>
    /// Validates fixes from the Terun source-generation and IL2CPP review.
    /// </summary>
    public static class Phase56Validation
    {
        private static int _passed;

        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 56: Terun Source Generation Hardening ===");
            _passed = 0;

            VerifyGeneratedNamesUseNamespaceIdentity();
            VerifyEmitterEscapesGeneratedPayloadIdentifiers();
            VerifyChineseTerunDocsDescribeCurrentPolicySurface();
            VerifySourceGeneratorHasReleaseTracking();

            Console.WriteLine($"Phase 56: {_passed} checks passed.");
        }

        private static void VerifyGeneratedNamesUseNamespaceIdentity()
        {
            Check(FoxgloveSourceEmitter.GeneratedSourceName("", "Telemetry") == "Telemetry_Terun.g.cs",
                "56A-1: generated names preserve legacy global-namespace file names");
            Check(FoxgloveSourceEmitter.GeneratedSourceName("Robotics.Sim", "Telemetry") == "Robotics_Sim_Telemetry_Terun.g.cs",
                "56A-2: generated names include namespace identity for collision avoidance");

            // 56A-3 is covered behaviorally by TerunGeneratorDiagnosticsAndChunkingTests; 56A-4 migrated to ManagerMcapCodecAndBoundaryContractsTests.
        }

        private static void VerifyEmitterEscapesGeneratedPayloadIdentifiers()
        {
            var source = FoxgloveSourceEmitter.EmitClass(
                "Phase56.Generated",
                "KeywordSource",
                new List<FoxgloveSourceEmitter.TopicMember>
                {
                    new FoxgloveSourceEmitter.TopicMember("_1", "System.Int32", "/phase56/mixed", 10f, ""),
                    new FoxgloveSourceEmitter.TopicMember("class", "System.Int32", "/phase56/mixed", 10f, ""),
                    new FoxgloveSourceEmitter.TopicMember(
                        "_velocity",
                        "UnityEngine.Vector3",
                        "/phase56/mixed",
                        10f,
                        "",
                        TerunGenerationDescriptorConstants.InheritEncoding,
                        typeShape: TerunReflectionTypeShapeBuilder.Build(typeof(UnityEngine.Vector3)))
                });

            Check(source.Contains("new Dictionary<string, object>"),
                "56B-1: emitter falls back to a string-keyed payload when JSON field names are not C# anonymous-property identifiers");
            Check(
                source.Contains("__terunCapture_0_0 = this._1;")
                && source.Contains("[\"1\"] = __terunCapture_0_0"),
                "56B-2: leading-underscore numeric member keeps its JSON field name and explicit capture access");
            Check(
                source.Contains("__terunCapture_0_1 = this.@class;")
                && source.Contains("[\"class\"] = __terunCapture_0_1"),
                "56B-3: keyword member access is escaped during capture while preserving its JSON field name");
            Check(
                source.Contains("__terunCapture_0_2 = this._velocity;")
                && source.Contains("[\"velocity\"] = new Dictionary<string, object> { [\"x\"] = __terunCapture_0_2.x"),
                "56B-4: Unity value builders reuse one explicitly this-qualified captured sample");
            Check(!source.Contains("new { 1 =") && !source.Contains("class = this.class"),
                "56B-5: emitter no longer writes invalid anonymous-object properties");
        }

        private static void VerifyChineseTerunDocsDescribeCurrentPolicySurface()
        {
            var doc = ReadRepoText("Packages/dev.unity2foxglove.sdk/Documentation~/zh/07_Terun自动发布.md");

            Check(!doc.Contains("RateHz =") && doc.Contains("省略 `Hz`")
                && doc.Contains("Default Subscribe Rate Hz"),
                "56C-1: Chinese Terun docs use the short Hz declaration and explain directional defaults");
            Check(doc.Contains("Policy") && doc.Contains("Trigger") && doc.Contains("Tolerance")
                && doc.Contains("OnlyIf") && doc.Contains("TERUN005"),
                "56C-2: Chinese Terun docs cover current publish policy and TERUN005 behavior");
        }

        private static void VerifySourceGeneratorHasReleaseTracking()
        {
            var shippedPath = RepoPath("Packages/dev.unity2foxglove.sdk/Editor/SourceGenerators/AnalyzerReleases.Shipped.md");
            Check(File.Exists(shippedPath),
                "56D-1: source generator project includes analyzer release tracking");

            var shipped = File.ReadAllText(shippedPath);
            foreach (var id in new[] { "TERUN001", "TERUN002", "TERUN003", "TERUN004", "TERUN005" })
                Check(shipped.Contains(id) && shipped.Contains("Terun"),
                    $"56D-2: analyzer release tracking lists {id}");
        }

        private static void Check(bool condition, string label)
        {
            if (!condition)
                throw new Exception("[FAIL] " + label);
            _passed++;
            Console.WriteLine("[PASS] " + label);
        }

        private static string ReadRepoText(string relativePath)
        {
            return File.ReadAllText(RepoPath(relativePath));
        }

        private static string RepoPath(string relativePath)
        {
            var root = Phase16Validation.FindRepoRoot();
            if (root == null)
                throw new InvalidOperationException("Could not find repository root.");
            return Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        }
    }
}
