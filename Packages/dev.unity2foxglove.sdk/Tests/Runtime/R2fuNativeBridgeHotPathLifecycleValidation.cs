// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase 165 validation for R2FU native bridge hot-path lifecycle guards.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    /// <summary>Source-shape validation for R2FU native bridge lifecycle hot paths.</summary>
    internal static class R2fuNativeBridgeHotPathLifecycleValidation
    {
        private const string AdapterPackage = "Packages/dev.unity2foxglove.ros2forunity";
        private const string NativeDir = AdapterPackage + "/Runtime/Native";
        private const string LifecycleGateFile = NativeDir + "/Ros2ForUnityNativeBridgeLifecycleGate.cs";

        private static int _passed;

        /// <summary>Runs the Phase 165 hot-path lifecycle validation.</summary>
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("--- R2FU Native Bridge Hot Path Lifecycle Validation ---");
            _passed = 0;

            VerifySharedLifecycleGateShape();
            VerifyFoxRunSubscriptionShutdownGate();
            VerifyRegistryAndProjectWiring();

            Console.WriteLine($"R2FU native bridge hot path performance: {_passed} checks passed.");
        }

        private static void VerifySharedLifecycleGateShape()
        {
            var source = ReadRepoText(LifecycleGateFile);

            Check(!source.Contains("Time.frameCount", StringComparison.Ordinal),
                "165-A7: lifecycle gate does not rely on per-frame scene-query memoization");
            Check(!source.Contains("EditorPlayModeStableDelaySeconds", StringComparison.Ordinal),
                "165-A8: lifecycle gate waits for scene readiness instead of a fixed Play Mode delay");

            var hierarchyHandler = RequiredMethod(source, "private static void OnEditorHierarchyChanged", "Ros2ForUnityNativeBridgeLifecycleGate.cs");
            Check(!hierarchyHandler.Contains("RefreshSceneState();", StringComparison.Ordinal),
                "165-A11: editor hierarchy refresh defers scene rebuild");
            var shutdownGate = RequiredMethod(source, "internal static bool IsShuttingDownForBridge", "Ros2ForUnityNativeBridgeLifecycleGate.cs");
            Check(!shutdownGate.Contains("IsActiveSceneCacheCurrent", StringComparison.Ordinal),
                "165-A12: bridge shutdown gate does not query active-scene cache freshness");
            Check(!source.Contains("new int[Math.Max(SceneManager.sceneCount, 1)]", StringComparison.Ordinal),
                "173-055-E1: lifecycle gate avoids getter-time array churn");
        }

        private static void VerifyFoxRunSubscriptionShutdownGate()
        {
            var hub = ReadRepoText(
                NativeDir + "/FoxRun/FoxRunRos2SubscriptionHub.cs");
            var hubTree = CSharpSyntaxTree.ParseText(
                hub,
                CSharpParseOptions.Default.WithPreprocessorSymbols(
                    "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
                    "UNITY_EDITOR_WIN"));
            var syntaxErrors = hubTree.GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .ToArray();
            var hubClass = hubTree.GetRoot()
                .DescendantNodes()
                .OfType<ClassDeclarationSyntax>()
                .SingleOrDefault(declaration =>
                    declaration.Identifier.ValueText == "FoxRunRos2SubscriptionHub");
            Check(syntaxErrors.Length == 0
                  && hubClass != null
                  && hubClass.Members.OfType<MethodDeclarationSyntax>()
                      .Any(method => method.Identifier.ValueText == "Update")
                  && hubClass.Members.OfType<MethodDeclarationSyntax>()
                      .Any(method => method.Identifier.ValueText == "BeginShutdown")
                  && hubClass.Members.OfType<MethodDeclarationSyntax>()
                      .Any(method => method.Identifier.ValueText == "ScanAndReconcile"),
                "165-C0: shared ROS2 subscription hub composer produces a symbol-active class with expected methods");
        }

        private static void VerifyRegistryAndProjectWiring()
        {
            var project = ReadRepoText("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj");
            var entry = PhaseValidationRegistry.Find(new[] { "--phase165" });

            Check(entry != null
                  && entry.Name == "R2FU native bridge hot path performance"
                  && entry.Category == ValidationCategory.CiSafe
                  && entry.Evidence == (ValidationEvidence.Behavior | ValidationEvidence.Performance)
                  && !entry.IncludeInDefault
                  && entry.Run == (Action)Validate,
                "165-E1: validation registry exposes descriptive Phase165 hot-path guard");
            Check(!project.Contains("Phase165Validation.cs", StringComparison.Ordinal),
                "165-E2: runtime validation project omits legacy Phase165Validation.cs");
        }

        private static string RequiredMethod(string source, string signature, string fileName)
        {
            var body = PhaseValidationSourceHelpers.SourceMethodWithPreprocessorSymbols(
                source, signature, "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR", "UNITY_EDITOR_WIN");
            if (body.Length == 0)
                throw new InvalidOperationException("[FAIL] missing method in " + fileName + ": " + signature);
            return body;
        }

        private static string ReadRepoText(string relativePath)
        {
            if (string.Equals(
                    relativePath.Replace('\\', '/'),
                    NativeDir + "/FoxRun/FoxRunRos2SubscriptionHub.cs",
                    StringComparison.Ordinal))
                return PhaseValidationSourceHelpers.ReadRos2ForUnitySubscriptionHubSources();

            var root = PhaseValidationSourceHelpers.FindRequiredRepoRoot();
            var path = Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                throw new FileNotFoundException("Missing repository file: " + relativePath, path);
            return File.ReadAllText(path);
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
