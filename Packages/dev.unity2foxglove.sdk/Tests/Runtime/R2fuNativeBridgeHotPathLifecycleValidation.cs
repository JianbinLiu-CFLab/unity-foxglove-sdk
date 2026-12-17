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
            VerifyRuntimeIdentityObservationIsCachedAndDiagnosed();
            VerifyPointCloud2PublishersPrewarmOutsideFrameCallback();
            VerifyFoxRunSubscriptionShutdownGate();
            VerifyRegistryAndProjectWiring();

            Console.WriteLine($"R2FU native bridge hot path performance: {_passed} checks passed.");
        }

        private static void VerifySharedLifecycleGateShape()
        {
            var source = ReadRepoText(LifecycleGateFile);

            Check(source.Contains("internal static class Ros2ForUnityNativeBridgeLifecycleGate", StringComparison.Ordinal),
                "165-A1: standalone native bridge lifecycle gate exists");
            Check(source.Contains("RuntimeInitializeLoadType.SubsystemRegistration", StringComparison.Ordinal)
                  && source.Contains("RuntimeInitializeLoadType.AfterSceneLoad", StringComparison.Ordinal),
                "165-A2: lifecycle gate resets and refreshes around Unity load phases");
            Check(source.Contains("SceneManager.sceneLoaded", StringComparison.Ordinal)
                  && source.Contains("SceneManager.activeSceneChanged", StringComparison.Ordinal),
                "165-A3: lifecycle gate refreshes scene state from scene lifecycle events");
            Check(source.Contains("Application.quitting", StringComparison.Ordinal)
                  && source.Contains("EditorApplication.playModeStateChanged", StringComparison.Ordinal)
                  && source.Contains("AssemblyReloadEvents.beforeAssemblyReload", StringComparison.Ordinal),
                "165-A4: lifecycle gate owns application, editor play-mode, and assembly reload shutdown windows");
            Check(source.Contains("Temp/__Backupscenes", StringComparison.Ordinal)
                  && source.Contains("SceneManager.sceneCount", StringComparison.Ordinal)
                  && source.Contains("SceneManager.GetSceneAt", StringComparison.Ordinal)
                  && source.Contains("scene.path", StringComparison.Ordinal)
                  && source.Contains("scene.name", StringComparison.Ordinal)
                  && source.Contains("EndsWith(\".backup\"", StringComparison.Ordinal),
                "165-A5: lifecycle gate preserves backup-scene detection coverage");
            Check(source.Contains("IsShuttingDownForBridge", StringComparison.Ordinal)
                  && source.Contains("IsBridgeSceneUnsafe", StringComparison.Ordinal)
                  && source.Contains("CanInitializeNativeRuntimeForBridge", StringComparison.Ordinal)
                  && source.Contains("IsStablePlayModeScene", StringComparison.Ordinal),
                "165-A6: lifecycle gate exposes cheap bridge-facing lifecycle state");
            Check(!source.Contains("Time.frameCount", StringComparison.Ordinal),
                "165-A7: lifecycle gate does not rely on per-frame scene-query memoization");
            Check(!source.Contains("EditorPlayModeStableDelaySeconds", StringComparison.Ordinal)
                  && source.Contains("OnEditorUpdateUntilPlayModeStable", StringComparison.Ordinal)
                  && source.Contains("_isStablePlayModeScene", StringComparison.Ordinal),
                "165-A8: lifecycle gate waits for scene readiness instead of a fixed Play Mode delay");
            Check(source.Contains("EditorApplication.hierarchyChanged", StringComparison.Ordinal)
                  && source.Contains("EditorSceneManager.sceneOpened", StringComparison.Ordinal)
                  && source.Contains("EditorSceneManager.sceneClosed", StringComparison.Ordinal),
                "165-A10: lifecycle gate refreshes cached scene state from editor hierarchy and scene restore events");

            var hierarchyHandler = RequiredMethod(source, "private static void OnEditorHierarchyChanged", "Ros2ForUnityNativeBridgeLifecycleGate.cs");
            Check(hierarchyHandler.Contains("_isStablePlayModeScene = false", StringComparison.Ordinal)
                  && hierarchyHandler.Contains("_sceneStateDirty = true", StringComparison.Ordinal)
                  && !hierarchyHandler.Contains("RefreshSceneState();", StringComparison.Ordinal),
                "165-A11: editor hierarchy refresh conservatively closes native bootstrap and defers scene rebuild");
            var bootstrapGate = PhaseValidationSourceHelpers.SourceProperty(
                "#define UNITY2FOXGLOVE_ROS2_FOR_UNITY\n#define UNITY_EDITOR\n" + source, "CanBootstrapBridge");
            var shutdownGate = RequiredMethod(source, "internal static bool IsShuttingDownForBridge", "Ros2ForUnityNativeBridgeLifecycleGate.cs");
            Check(source.Contains("_lastRefreshedActiveSceneHandle", StringComparison.Ordinal)
                  && source.Contains("_lastRefreshedActiveSceneHandle = activeScene.handle", StringComparison.Ordinal)
                  && source.Contains("SceneManager.GetActiveScene().handle == _lastRefreshedActiveSceneHandle", StringComparison.Ordinal)
                  && bootstrapGate.Contains("IsActiveSceneCacheCurrent", StringComparison.Ordinal)
                  && !shutdownGate.Contains("IsActiveSceneCacheCurrent", StringComparison.Ordinal),
                "165-A12: lifecycle gate keeps active-scene freshness on cold bootstrap paths without querying it in bridge updates");
            var nativeInitGate = RequiredMethod(source, "internal static bool CanInitializeNativeRuntimeForBridge", "Ros2ForUnityNativeBridgeLifecycleGate.cs");
            Check(nativeInitGate.Contains("RefreshSceneStateIfNeeded();", StringComparison.Ordinal)
                  && nativeInitGate.Contains("!_nativeReloadWindow", StringComparison.Ordinal)
                  && nativeInitGate.Contains("_isStablePlayModeScene", StringComparison.Ordinal)
                  && nativeInitGate.Contains("!IsBridgeSceneUnsafe(ownerScene)", StringComparison.Ordinal),
                "165-A13: lifecycle gate refreshes dirty scene state before cold native runtime initialization");
            Check(source.Contains("private static volatile bool _sceneStateDirty = true", StringComparison.Ordinal)
                  && source.Contains("private static volatile int _unsafeSceneHandleCount", StringComparison.Ordinal)
                  && source.Contains("EnsureUnsafeSceneHandleCapacity", StringComparison.Ordinal)
                  && !source.Contains("new int[Math.Max(SceneManager.sceneCount, 1)]", StringComparison.Ordinal),
                "173-055-E1: lifecycle gate reuses unsafe-scene handle storage and avoids getter-time array churn");
        }

        private static void VerifyRuntimeIdentityObservationIsCachedAndDiagnosed()
        {
            var source = ReadRepoText(
                NativeDir + "/Ros2ForUnityNativeRuntimeIdentity.cs");
            Check(source.Contains("_cachedObservationKey", StringComparison.Ordinal)
                  && source.Contains("BuildObservationKey", StringComparison.Ordinal)
                  && source.Contains("FileStamp", StringComparison.Ordinal)
                  && source.Contains("ResetForRuntimeLoss", StringComparison.Ordinal),
                "165-A14: native runtime identity observations are cached and reset after runtime loss");
            Check(source.Contains("Debug.LogWarning", StringComparison.Ordinal)
                  && source.Contains("runtime manifest validation failed", StringComparison.Ordinal),
                "165-A15: native runtime identity failures emit a one-time diagnostic");
        }

        private static void VerifyPointCloud2PublishersPrewarmOutsideFrameCallback()
        {
            var source = ReadRepoText(NativeDir + "/Ros2ForUnityPackedPointCloudBridge.cs");
            var refreshBody = RequiredMethod(source, "private void RefreshBindings()", "Ros2ForUnityPackedPointCloudBridge.cs");
            var scanBody = RequiredMethod(source, "private void ScanScene(Scene scene)", "Ros2ForUnityPackedPointCloudBridge.cs");
            var registerBody = RequiredMethod(source, "private void RegisterPublisherBinding", "Ros2ForUnityPackedPointCloudBridge.cs");
            var callbackBody = RequiredMethod(source, "private void OnPackedPointCloudFrameReady", "Ros2ForUnityPackedPointCloudBridge.cs");
            var prewarmBody = RequiredMethod(source, "public void PrewarmPublishers", "Ros2ForUnityPackedPointCloudBridge.cs");
            var deskewPrewarmBody = RequiredMethod(source, "private string ResolvePrewarmDeskewedTopic", "Ros2ForUnityPackedPointCloudBridge.cs");

            Check(SyntaxFactory.ParseMemberDeclaration(refreshBody).DescendantNodes()
                      .OfType<InvocationExpressionSyntax>().Any(invocation => invocation.Expression is IdentifierNameSyntax name
                          && name.Identifier.ValueText == "ScanScene")
                  && scanBody.Contains("RegisterPublisherBinding(publisher)", StringComparison.Ordinal)
                  && registerBody.Contains("PrewarmPublishers(_ros2Unity)", StringComparison.Ordinal),
                "165-PC1: PointCloud2 bridge prewarms DDS publishers while scan refresh registers bindings");
            Check(prewarmBody.Contains("TryEnsurePublisher(ros2Unity, Topic", StringComparison.Ordinal)
                  && prewarmBody.Contains("ResolvePrewarmDeskewedTopic()", StringComparison.Ordinal)
                  && prewarmBody.Contains("TryEnsurePublisher(ros2Unity, deskewedTopic", StringComparison.Ordinal),
                "165-PC2: PointCloud2 bridge prewarms both raw and deskewed DDS publishers");
            Check(prewarmBody.Contains("PrewarmTfAnchorPublisher()", StringComparison.Ordinal),
                "165-PC2b: PointCloud2 bridge prewarms the optional TF anchor publisher outside frame callbacks");
            Check(deskewPrewarmBody.Contains("PointCloudMotionCompensationOutputPolicy.RawOnly", StringComparison.Ordinal)
                  && deskewPrewarmBody.Contains("PointCloudMotionCompensationOutputPolicy.ReplaceOutput", StringComparison.Ordinal)
                  && deskewPrewarmBody.Contains("MotionCompensatedPackedPointCloudTopic", StringComparison.Ordinal),
                "165-PC3: PointCloud2 bridge prewarm respects motion-compensation output policy");
            Check(callbackBody.Contains("TryEnsurePublisher(ros2Unity, frameTopic", StringComparison.Ordinal),
                "165-PC4: PointCloud2 frame callback keeps lazy publisher creation as a configuration-change fallback");
        }

        private static void VerifyFoxRunSubscriptionShutdownGate()
        {
            var gate = ReadRepoText(LifecycleGateFile);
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
            var backend = ReadRepoText(
                NativeDir + "/FoxRun/Ros2ForUnityFoxRunInboundBackend.cs");
            var update = RequiredMethod(
                hub,
                "private void Update()",
                "FoxRunRos2SubscriptionHub.cs");
            var ensureNode = RequiredMethod(
                hub,
                "private bool TryEnsureNodeOwner",
                "FoxRunRos2SubscriptionHub.cs");
            var addBinding = RequiredMethod(
                hub,
                "private void AddBinding<T>",
                "FoxRunRos2SubscriptionHub.cs");
            var backendRegister = RequiredMethod(
                backend,
                "public FoxRunRos2NativeBackendRegistration Register<T>",
                "Ros2ForUnityFoxRunInboundBackend.cs");

            var shutdownIndex = update.IndexOf(
                "IsShuttingDownForBridge(gameObject.scene)",
                StringComparison.Ordinal);
            Check(shutdownIndex >= 0
                  && shutdownIndex < update.IndexOf("ScanAndReconcile();", StringComparison.Ordinal)
                  && shutdownIndex < update.IndexOf("DrainBindings(", StringComparison.Ordinal),
                "FoxRun inbound host fail-closes Update before scan or native message work");

            var initGateIndex = ensureNode.IndexOf(
                "CanInitializeNativeRuntimeForBridge(gameObject.scene)",
                StringComparison.Ordinal);
            Check(gate.Contains("!_nativeReloadWindow", StringComparison.Ordinal)
                  && gate.Contains("anyBackupSceneLoaded", StringComparison.Ordinal)
                  && gate.Contains("Temp/__Backupscenes/", StringComparison.Ordinal)
                  && initGateIndex >= 0
                  && initGateIndex < ensureNode.IndexOf("GetComponent<", StringComparison.Ordinal)
                  && initGateIndex < ensureNode.IndexOf(".Ok()", StringComparison.Ordinal)
                  && initGateIndex < ensureNode.IndexOf("CreateNode(", StringComparison.Ordinal)
                  && IsGuardedSubscriptionCall(addBinding, "Ros2ForUnityNativeBridgeLifecycleGate.CanInitializeNativeRuntimeForBridge(gameObject.scene)",
                      "binding.TryRegister", false)
                  && IsGuardedSubscriptionCall(backendRegister, "_canUseNativeRuntime()", "_driver.CreateSubscription", true),
                "backup scenes and reload windows close every Ros2cs.Init-reachable inbound initialization path");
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
            Check(project.Contains("R2fuNativeBridgeHotPathLifecycleValidation.cs", StringComparison.Ordinal)
                  && !project.Contains("Phase165Validation.cs", StringComparison.Ordinal),
                "165-E2: runtime validation project compiles descriptive Phase165 validation file");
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

        private static bool IsGuardedSubscriptionCall(string method, string gate, string operation, bool returnsOnDenial)
        {
            var body = SyntaxFactory.ParseMemberDeclaration(method);
            var expectedGate = SyntaxFactory.ParseExpression(returnsOnDenial ? "!" + gate : gate);
            var expectedCall = SyntaxFactory.ParseExpression(operation);
            var call = body.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(node => SyntaxFactory.AreEquivalent(node.Expression, expectedCall));
            if (!returnsOnDenial)
                return call.Ancestors().OfType<IfStatementSyntax>().Any(branch =>
                    SyntaxFactory.AreEquivalent(branch.Condition, expectedGate) && branch.Statement.Span.Contains(call.Span));

            return call.Ancestors().OfType<BlockSyntax>().Any(block => block.Statements.OfType<IfStatementSyntax>()
                .Any(branch => branch.Span.End < call.SpanStart && SyntaxFactory.AreEquivalent(branch.Condition, expectedGate)
                    && branch.Statement is BlockSyntax denied && denied.Statements.Last() is ReturnStatementSyntax));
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
