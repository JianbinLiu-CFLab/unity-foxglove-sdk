// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: AST and structured contract tests for native ROS 2 subscription boundaries.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class NativeSubscriptionBoundaryStructuralContractTests
    {
        private const string CoreRoot = "Packages/dev.unity2foxglove.sdk";
        private const string AdapterRoot = "Packages/dev.unity2foxglove.ros2forunity";

        private static readonly string[] R2fuEditorSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_EDITOR",
            "UNITY_EDITOR_WIN",
            "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
        };

        private static readonly string[] R2fuPlayerSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_STANDALONE_WIN",
            "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
        };

        [Fact]
        public void SessionDiagnosticsAndOptionalLanesContracts()
        {
            var managerTree = ParseTree(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.cs");
            var syncTree = ParseTree(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.FoxRunSubscriptionSession.cs");
            var syncMethod = FindMethod(syncTree, "SyncFoxRunSubscriptionSession");
            var syncIf = syncMethod.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(s => CollectIdentifiers(s.Condition).Contains("_enableFoxRunInbound"));
            Assert.NotNull(syncIf);
            Assert.Contains("BeginFoxRunSubscriptionSessionIfNeeded", CollectIdentifiers(syncIf.Statement));
            Assert.Contains("EndFoxRunSubscriptionSession", CollectIdentifiers(syncMethod));
            Assert.Contains("SyncFoxRunSubscriptionSession", CollectIdentifiers(FindMethod(managerTree, "Update")));

            var providersTree = ParseTree(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.FoxRunTransportProviders.cs");
            var providerFields = CollectFieldNames(providersTree);
            Assert.Contains("_foxRunPublishTransportIds", providerFields);
            Assert.Contains("_foxRunSubscribeTransportId", providerFields);
            Assert.Contains("FoxgloveWebSocketTransport", CollectIdentifiers(providersTree));
            Assert.DoesNotContain("string.IsNullOrWhiteSpace(_foxRunSubscribeTransportId)", CollectInvocations(providersTree));

            var inboundTree = ParseTree(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.Inbound.cs");
            Assert.Contains("DefaultFoxRunSubscribeTransportId", CollectPropertyNames(inboundTree));
            Assert.Contains("ConfiguredFoxRunSubscribeTransportId", CollectIdentifiers(inboundTree));

            var migrationTree = ParseTree(CoreRoot + "/Runtime/Components/Manager/FoxgloveManager.FoxRunPolicyMigration.cs");
            Assert.Contains(migrationTree.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "OnAfterDeserialize" && m.ExplicitInterfaceSpecifier != null);
            Assert.DoesNotContain("_defaultFoxRunSubscriptionSource", CollectIdentifiers(migrationTree));

            var attributeTree = ParseTree(CoreRoot + "/Runtime/Components/Attributes/FoxRunAttribute.cs");
            var attributeProps = CollectPropertyNames(attributeTree);
            Assert.Contains("PublishTransportIds", attributeProps);
            Assert.Contains("SubscribeTransportId", attributeProps);
            Assert.DoesNotContain("FoxRunEndpoint", CollectIdentifiers(attributeTree));

            var providerTree = ParseTree(AdapterRoot + "/Runtime/Native/FoxRun/FoxRunRos2TransportProvider.cs", R2fuEditorSymbols);
            var providerClass = providerTree.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .FirstOrDefault(c => c.Identifier.ValueText == "FoxRunRos2TransportProvider");
            Assert.NotNull(providerClass);
            Assert.Contains(providerClass.Modifiers, m => m.IsKind(SyntaxKind.SealedKeyword));
            var providerMethods = providerTree.DescendantNodes().OfType<MethodDeclarationSyntax>().ToArray();
            Assert.Contains(providerMethods,
                m => m.Identifier.ValueText == "Publish" && m.ReturnType.ToString() == "FoxRunTransportPublishResult");
            Assert.Contains(providerMethods,
                m => m.Identifier.ValueText == "Subscribe" && m.ReturnType.ToString() == "FoxRunTransportSubscribeResult");

            var emitterTree = ParseTree(AdapterRoot + "/Editor/Native/FoxRun/Ros2InputDispatchEmitter.cs", R2fuEditorSymbols);
            var emitterStrings = CollectStringLiterals(emitterTree);
            Assert.Contains(emitterStrings, s => s.Contains("Register<", StringComparison.Ordinal));
            Assert.Contains(emitterStrings, s => s.Contains("static (source, budget) => __FoxRunRos2Copy_", StringComparison.Ordinal));
            Assert.Contains(emitterStrings, s => s.Contains("owned => __FoxRunRos2Apply_", StringComparison.Ordinal));
            Assert.Contains(emitterStrings, s => s.Contains(".TryEnqueueOwnedAfterAdmission(", StringComparison.Ordinal));
            Assert.DoesNotContain("MakeGenericMethod", CollectIdentifiers(emitterTree));
            Assert.DoesNotContain("Activator", CollectIdentifiers(emitterTree));
            Assert.DoesNotContain("EnqueueRaw", CollectIdentifiers(emitterTree));

            var routerTree = ParseTree(CoreRoot + "/Runtime/Components/FoxRun/FoxRunInputRouter.cs");
            var routerDispatch = ParseTree(CoreRoot + "/Runtime/Components/FoxRun/Decomposed/FoxRunInputRouter/Dispatch.cs");
            var routerLifetime = ParseTree(CoreRoot + "/Runtime/Components/FoxRun/Decomposed/FoxRunInputRouter/Lifetime.cs");
            var routerIds = new HashSet<string>(CollectIdentifiers(routerTree));
            routerIds.UnionWith(CollectIdentifiers(routerDispatch));
            routerIds.UnionWith(CollectIdentifiers(routerLifetime));
            Assert.Contains("SubscribeTransportId", routerIds);
            Assert.Contains("SupportsWebSocket", routerIds);
            Assert.Contains("FoxgloveWebSocketTransport", routerIds);

            var coreDiagTree = ParseTree(CoreRoot + "/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator.Diagnostics.cs");
            var regionNames = coreDiagTree.DescendantTrivia(descendIntoTrivia: true)
                .Where(t => t.IsKind(SyntaxKind.RegionDirectiveTrivia))
                .Select(t => t.ToString())
                .ToArray();
            var commentTrivia = coreDiagTree.DescendantTrivia(descendIntoTrivia: true)
                .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
                .Select(t => t.ToString())
                .ToArray();
            Assert.Contains(regionNames, r => r.Contains("FoxRun publish diagnostics (FOXRUN001-199)", StringComparison.Ordinal));
            Assert.Contains(regionNames, r => r.Contains("FoxRun Subscribe diagnostics (FOXRUN200-399)", StringComparison.Ordinal));
            Assert.Contains(regionNames, r => r.Contains("FoxRun cross-direction diagnostics (FOXRUN600+)", StringComparison.Ordinal));
            Assert.Contains(commentTrivia, c => c.Contains("Legacy FoxRun diagnostic IDs 023 through 044 and unshipped IDs 201, 205, 206, 214, 400, 401, and 601 are permanently retired and must never be reused.", StringComparison.Ordinal));
            Assert.DoesNotContain(regionNames, r => r.Contains("PublishAndSubscribe diagnostics", StringComparison.Ordinal));

            var r2fuDiagTree = ParseTree(AdapterRoot + "/Editor/SourceGenerators/src/FoxRunR2fuDiagnostics.cs");
            var r2fuDiagStrings = CollectStringLiterals(r2fuDiagTree);
            for (var number = 1; number <= 16; number++)
            {
                var id = "FOXR2F" + number.ToString("000");
                Assert.Contains(id, r2fuDiagStrings);
            }

            var propsDoc = XDocument.Load(RepoPath(CoreRoot + "/Tests/FoxgloveSdk.TestSurface.props"));
            Assert.Contains(propsDoc.Descendants(), e =>
                e.Name.LocalName == "Compile"
                && ((string)e.Attribute("Remove") ?? string.Empty).Contains("Runtime/Native/**/*.cs", StringComparison.Ordinal));
            Assert.Contains(propsDoc.Descendants(), e =>
                e.Name.LocalName == "Compile"
                && ((string)e.Attribute("Include") ?? string.Empty).Contains("Runtime/Native/FoxRun/**/*.cs", StringComparison.Ordinal));
            Assert.Contains(propsDoc.Descendants(), e =>
                e.Name.LocalName == "Compile"
                && ((string)e.Attribute("Include") ?? string.Empty).Contains("Ros2ForUnityNativeBridgeLifecycleGate.cs", StringComparison.Ordinal));
            var hintPaths = propsDoc.Descendants()
                .Where(e => e.Name.LocalName == "HintPath")
                .Select(e => e.Value)
                .ToArray();
            foreach (var dll in new[] { "ros2cs_common.dll", "ros2cs_core.dll", "std_msgs_assembly.dll", "geometry_msgs_assembly.dll", "sensor_msgs_assembly.dll" })
            {
                Assert.Contains(hintPaths, h => h.EndsWith(dll, StringComparison.Ordinal));
            }

            foreach (var csprojRel in new[]
            {
                CoreRoot + "/Tests/Unit/FoxgloveSdk.UnitTests.csproj",
                CoreRoot + "/Tests/Runtime/FoxgloveSdk.Tests.csproj",
            })
            {
                var doc = XDocument.Load(RepoPath(csprojRel));
                var allXmlValues = doc.Descendants()
                    .SelectMany(e => new[] { e.Value }.Concat(e.Attributes().Select(a => a.Value)))
                    .ToArray();
                Assert.Contains(allXmlValues, v => v.Contains("IncludeRos2ForUnityNative", StringComparison.Ordinal));
                Assert.Contains(allXmlValues, v => v.Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", StringComparison.Ordinal));
                Assert.Contains(allXmlValues, v => v.Contains("Ros2ForUnityNativeCompileStubs.cs", StringComparison.Ordinal));
                Assert.Contains(doc.Descendants(), e =>
                    e.Name.LocalName == "Target"
                    && string.Equals((string)e.Attribute("Name"), "ValidatePhase179NativeCompileSurface", StringComparison.Ordinal));
            }

            var stubTree = ParseTree(CoreRoot + "/Tests/NativeCompileStubs/Ros2ForUnityNativeCompileStubs.cs", R2fuEditorSymbols);
            var stubTypes = CollectTypeNames(stubTree);
            Assert.Contains("ROS2UnityComponent", stubTypes);
            Assert.Contains("ROS2Node", stubTypes);
            var nodeType = stubTree.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "ROS2Node");
            var createSub = nodeType.Members.OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == "CreateSubscription" && m.TypeParameterList != null);
            Assert.NotNull(createSub);
            Assert.Contains(createSub.ConstraintClauses, c => c.ToString().Contains("Message", StringComparison.Ordinal) && c.ToString().Contains("new()", StringComparison.Ordinal));
            Assert.Contains(nodeType.Members.OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "RemoveSubscription"
                    && m.ParameterList.Parameters.Count >= 1
                    && m.ParameterList.Parameters[0].Type.ToString() == "ISubscriptionBase");

            var runtimeProj = XDocument.Load(RepoPath(CoreRoot + "/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            Assert.Equal(1, runtimeProj.Descendants().Count(e =>
                e.Name.LocalName == "Compile"
                && string.Equals((string)e.Attribute("Include"), "FoxRunRos2NativeSubscriptionValidation.cs", StringComparison.Ordinal)));
        }

        [Fact]
        public void NativeHostLifecycleAndDiagnosticsContracts()
        {
            const string nativeRoot = AdapterRoot + "/Runtime/Native/";
            var hubTree = ParseTree(nativeRoot + "FoxRun/FoxRunRos2SubscriptionHub.cs", R2fuEditorSymbols);
            var hubScanTree = ParseTree(nativeRoot + "FoxRun/Decomposed/FoxRunRos2SubscriptionHub/FoxRunRos2SubscriptionHub.Scanning.cs", R2fuEditorSymbols);
            var hubBindTree = ParseTree(nativeRoot + "FoxRun/Decomposed/FoxRunRos2SubscriptionHub/FoxRunRos2SubscriptionHub.Bindings.cs", R2fuEditorSymbols);
            var hubLifeTree = ParseTree(nativeRoot + "FoxRun/Decomposed/FoxRunRos2SubscriptionHub/FoxRunRos2SubscriptionHub.Lifecycle.cs", R2fuEditorSymbols);
            var hubIds = CollectIdentifiers(hubTree);
            hubIds.UnionWith(CollectIdentifiers(hubScanTree));
            hubIds.UnionWith(CollectIdentifiers(hubBindTree));
            hubIds.UnionWith(CollectIdentifiers(hubLifeTree));
            Assert.Contains("PauseForLifecycleWindow", CollectMethodNames(hubScanTree));
            var hubUpdate = FindMethod(hubScanTree, "Update");
            var lifecyclePauseIf = hubUpdate.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(s =>
                    s.Condition is BinaryExpressionSyntax cond
                    && cond.IsKind(SyntaxKind.LogicalAndExpression)
                    && cond.Left is InvocationExpressionSyntax leftCall
                    && leftCall.Expression.ToString() == "Ros2ForUnityNativeBridgeLifecycleGate.IsShuttingDownForBridge"
                    && leftCall.ArgumentList.Arguments.Count == 1
                    && leftCall.ArgumentList.Arguments[0].Expression.ToString() == "gameObject.scene"
                    && cond.Right is PrefixUnaryExpressionSyntax rightNot
                    && rightNot.IsKind(SyntaxKind.LogicalNotExpression)
                    && rightNot.Operand.ToString() == "Ros2ForUnityNativeBridgeLifecycleGate.CanBootstrapBridge");
            Assert.NotNull(lifecyclePauseIf);
            var pauseBodyStatements = lifecyclePauseIf.Statement is BlockSyntax pauseBlock
                ? pauseBlock.Statements.ToList()
                : new List<StatementSyntax> { lifecyclePauseIf.Statement };
            var pauseIndex = pauseBodyStatements.FindIndex(st =>
                st is ExpressionStatementSyntax es
                && es.Expression is InvocationExpressionSyntax inv
                && inv.Expression.ToString() == "PauseForLifecycleWindow"
                && inv.ArgumentList.Arguments.Count == 0);
            Assert.True(pauseIndex >= 0, "Lifecycle window guard must call PauseForLifecycleWindow().");
            Assert.True(pauseBodyStatements.Skip(pauseIndex + 1).Any(st => st is ReturnStatementSyntax),
                "Lifecycle window guard must return after PauseForLifecycleWindow().");
            Assert.DoesNotContain("BeginShutdown", CollectIdentifiers(lifecyclePauseIf.Statement));
            Assert.Contains("FoxRunRos2NativeRuntimeAdmission", CollectTypeNames(hubTree));
            Assert.Contains("ReadGeneration", hubIds);
            Assert.Contains("GetDiagnosticSnapshots", CollectMethodNames(hubTree));
            Assert.Contains("FoxRunRos2SourceDiscovery", hubIds);
            foreach (var tree in new[] { hubTree, hubScanTree, hubBindTree, hubLifeTree })
            {
                Assert.DoesNotContain(tree.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                    m => m.Expression.ToString() == "exception" && m.Name.Identifier.ValueText == "Message");
            }

            var ensureNode = FindMethod(hubScanTree, "TryEnsureNodeOwner");
            Assert.Contains(ensureNode.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "FoxRunRos2NativeRuntimeAdmission");
            Assert.Contains("CanUseNativeRuntimeNow", CollectIdentifiers(ensureNode));
            Assert.Contains("CanInitializeNativeRuntimeForBridge", CollectIdentifiers(ensureNode));

            var applyPolicy = FindMethod(hubScanTree, "ApplySessionPolicy");
            Assert.Contains("Activate", CollectIdentifiers(applyPolicy));
            Assert.DoesNotContain("TryEnsureNodeOwner", CollectIdentifiers(applyPolicy));

            var scan = FindMethod(hubScanTree, "ScanAndReconcile");
            Assert.Contains("FoxRunRos2SourceDiscovery", CollectIdentifiers(scan));
            Assert.Contains("FoxRunRos2RegisterSubscriptions", CollectIdentifiers(scan));
            Assert.Contains(scan.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_sources.Clear");

            var addBinding = FindMethod(hubScanTree, "AddBinding");
            Assert.DoesNotContain("ActiveGeneration", CollectIdentifiers(addBinding));

            var beginShutdown = FindMethod(hubLifeTree, "BeginShutdown");
            Assert.Contains(beginShutdown.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                    && a.Left.ToString() == "Application.quitting"
                    && a.Right.ToString() == "OnApplicationQuitting");

            var admission = hubTree.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "FoxRunRos2NativeRuntimeAdmission");
            var canUse = FindMethod(admission, "CanUseNativeRuntimeNow");
            Assert.Contains("CanInitializeNativeRuntimeForBridge", CollectIdentifiers(canUse));
            Assert.Contains("_ownerScene", CollectIdentifiers(canUse));
            Assert.Contains(canUse.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.GreaterThanOrEqualExpression)
                    && b.Left.ToString() == "_activeSession.ReadGeneration()"
                    && b.Right.ToString() == "0");
            Assert.DoesNotContain("FoxRunRos2SubscriptionHub", CollectIdentifiers(admission));

            var hubStrings = CollectStringLiterals(hubScanTree);
            Assert.Contains("ROS_DISTRO", hubStrings);
            Assert.Contains("RMW_IMPLEMENTATION", hubStrings);
            Assert.DoesNotContain("RuntimeInitializeOnLoadMethod", hubIds);
            Assert.DoesNotContain("HideAndDontSave", hubIds);

            var lifecycleGate = ParseTree(nativeRoot + "Ros2ForUnityNativeBridgeLifecycleGate.cs", R2fuEditorSymbols);
            var canBootstrap = lifecycleGate.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .First(p => p.Identifier.ValueText == "CanBootstrapBridge");
            Assert.Contains(canBootstrap.DescendantNodes().OfType<PrefixUnaryExpressionSyntax>(),
                u => u.IsKind(SyntaxKind.LogicalNotExpression) && u.Operand.ToString() == "_nativeReloadWindow");

            var providerTree = ParseTree(nativeRoot + "FoxRun/FoxRunRos2TransportProvider.cs", R2fuEditorSymbols);
            var providerIds = CollectIdentifiers(providerTree);
            Assert.Contains("GetOrAddOwnedHub", providerIds);
            Assert.Contains("RegisterFoxRunTransportProvider", providerIds);

            var backendTree = ParseTree(nativeRoot + "FoxRun/Ros2ForUnityFoxRunInboundBackend.cs", R2fuEditorSymbols);
            var registerCall = FindMethod(backendTree, "Register").DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(i => i.Expression.ToString() == "_driver.CreateSubscription");
            Assert.NotNull(registerCall);
            Assert.Contains(registerCall.ArgumentList.Arguments, a => a.Expression.ToString() == "callback");

            var diagTree = ParseTree(nativeRoot + "FoxRun/FoxRunRos2SubscriptionDiagnostics.cs", R2fuEditorSymbols);
            var diagTypes = CollectTypeNames(diagTree);
            Assert.Contains("FoxRunRos2SubscriptionDiagnosticSnapshot", diagTypes);
            Assert.Contains("FoxRunRos2SubscriptionRuntimeDiagnostics", diagTypes);
            Assert.Contains("FoxRunRos2SubscriptionAcceptanceSnapshot", diagTypes);
            Assert.Contains("FoxRunRos2AcceptanceAttemptSnapshot", diagTypes);
            Assert.Contains("FoxRunRos2SubscriptionAcceptanceDiagnostics", diagTypes);
            var diagMethods = CollectMethodNames(diagTree);
            Assert.Contains("IsSingleApplyLatestWinsComplete", CollectPropertyNames(diagTree));
            foreach (var m in new[]
            {
                "GetSnapshots",
                "ReconcileLoggedDiagnosticsForContract",
                "HasSnapshotForDiagnostic",
                "ArmAttempt",
                "TryGetAttempt",
                "EndAttempt",
                "TryCompleteAcceptanceAttempt",
            })
            {
                Assert.Contains(m, diagMethods);
            }
            var diagIds = CollectIdentifiers(diagTree);
            Assert.Contains("FoxRunRos2PublicDiagnostic", diagIds);
            Assert.Contains("Describe", diagIds);
            Assert.Contains("_lastLogged", diagIds);
            Assert.Contains(diagTree.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "LoggedDiagnostic"
                    && o.ArgumentList != null
                    && o.ArgumentList.Arguments.Count == 2);
            var diagStrings = CollectStringLiterals(diagTree);
            Assert.Contains("rmw_fastrtps_cpp", diagStrings);
            Assert.Contains("rmw_zenoh_cpp", diagStrings);
            Assert.Contains("ROS2 Native / FastDDS (DDS)", diagStrings);
            Assert.Contains("ROS2 Native / Zenoh", diagStrings);

            var backendBoundary = ParseTree(nativeRoot + "FoxRun/IFoxRunRos2NativeBackend.cs", R2fuEditorSymbols);
            Assert.Contains("FoxRunRos2PublicDiagnostic", CollectTypeNames(backendBoundary));

            var optInspector = ParseTree(AdapterRoot + "/Editor/Native/FoxRunRos2SubscriptionDiagnosticsInspector.cs", R2fuEditorSymbols);
            Assert.Contains("DrawFoxRunNativeSubscriptionDiagnostics", CollectMethodNames(optInspector));
            Assert.Contains("GetSnapshots", CollectIdentifiers(optInspector));
            Assert.Contains("DrawCopyableField", CollectIdentifiers(optInspector));

            var optAsmdef = JObject.Parse(ReadRepoText(AdapterRoot + "/Editor/Native/Unity2Foxglove.Ros2ForUnity.Native.Editor.asmdef"));
            RequireJsonArrayItems(optAsmdef, "references", "Unity2Foxglove.Ros2ForUnity.Native", "Unity.FoxgloveSDK", "Unity2Foxglove.Ros2ForUnity.Editor");
            RequireJsonArrayItems(optAsmdef, "defineConstraints", "UNITY2FOXGLOVE_ROS2_FOR_UNITY");

            var drawerTree = ParseTree(AdapterRoot + "/Editor/Native/FoxRunR2fuProviderDrawer.cs", R2fuEditorSymbols);
            var drawerIds = CollectIdentifiers(drawerTree);
            Assert.Contains("IFoxRunTransportProviderDrawer", drawerIds);
            Assert.Contains("FoxRunRos2SubscriptionDiagnosticsInspector", drawerIds);
            Assert.Contains("DrawFoxRunNativeSubscriptionDiagnostics", drawerIds);

            var drawerRegistry = ParseTree(CoreRoot + "/Editor/Manager/FoxRunTransportProviderDrawerRegistry.cs");
            var captureMethod = FindMethod(drawerRegistry, "Capture");
            Assert.Contains("IReadOnlyList<IFoxRunTransportProviderDrawer>", captureMethod.ReturnType.ToString(), StringComparison.Ordinal);

            var publishInspector = ParseTree(CoreRoot + "/Editor/Manager/FoxgloveManagerEditor.PublishData.cs");
            Assert.Contains(publishInspector.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "FoxRunTransportProviderDrawerRegistry.Capture");

            var runtimeTopics = ParseTree(CoreRoot + "/Editor/Manager/FoxgloveManagerEditor.FoxServices.cs");
            var topicStrings = CollectStringLiterals(runtimeTopics);
            Assert.Contains("FoxRun Runtime Topics", topicStrings);
            Assert.Contains("Publish Topics", topicStrings);
            Assert.Contains("Subscribe Topics", topicStrings);
            Assert.Contains("No generated FoxRun topic metadata is registered in this domain.", CollectStringLiterals(FindMethod(runtimeTopics, "DrawFoxRunTopicSummary")));
        }

        [Fact]
        public void OwnershipProbeAndAcceptanceSurfaceContracts()
        {
            const string probePath = "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase179Ros2OwnershipProbe.cs";
            var probeEditor = ParseTree(probePath, R2fuEditorSymbols);
            var probePlayer = ParseTree(probePath, R2fuPlayerSymbols);
            var probeNoRos = ParseTree(probePath, new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN" });

            Assert.Contains(CollectStringLiterals(probeNoRos), s => s.Contains("ROS2 native subscription support is unavailable", StringComparison.Ordinal));
            Assert.Contains("/foxrun/phase179/string", CollectStringLiterals(probeEditor));
            Assert.Contains("/foxrun/phase179/string", CollectStringLiterals(probePlayer));
            var probeFields = CollectFieldNames(probeEditor);
            foreach (var field in new[]
            {
                "inputString",
                "capturedSessionEnabled",
                "capturedSessionGeneration",
                "capturedDefaultSubscribeTransportId",
                "capturedFoxgloveEncoding",
                "capturedDeliveryReliability",
                "capturedDeliveryDurability",
                "capturedDeliveryHistory",
                "capturedDeliveryDepth",
                "nextFrameReadableCount",
                "bindingReceivedCount",
                "bindingReplacedCount",
                "bindingAppliedCount",
                "bindingPendingCount",
                "disableNoApplyPassCount",
                "_disablePendingArmed",
                "_lastObservedLength",
                "_lastObservedFingerprint",
                "_pendingNextFrameLength",
                "_pendingNextFrameFingerprint",
            })
            {
                Assert.Contains(field, probeFields);
            }

            var probeIds = CollectIdentifiers(probeEditor);
            Assert.Contains("FoxRunRos2TransportProvider", probeIds);
            Assert.Contains("BorrowedLifetimeEvidence", CollectPropertyNames(probeEditor));
            Assert.Contains("MaximumMarkersPerEnable", probeIds);
            Assert.Contains("CanEmitMarker", CollectPropertyNames(probeEditor));
            Assert.Contains("_evidenceComplete", probeIds);
            Assert.DoesNotContain("_lastObservedValue", probeIds);
            Assert.Contains("TryCompleteArmedBurstAttempt", probeIds);
            var tryCompleteBurst = FindMethod(probeEditor, "TryCompleteArmedBurstAttempt");
            var epochGuardIf = tryCompleteBurst.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(s =>
                    s.Condition is BinaryExpressionSyntax orCond
                    && orCond.IsKind(SyntaxKind.LogicalOrExpression)
                    && orCond.Left is BinaryExpressionSyntax neq
                    && neq.IsKind(SyntaxKind.NotEqualsExpression)
                    && neq.Left.ToString() == "_latestAttemptSnapshot.Epoch"
                    && neq.Right.ToString() == "completedEpoch"
                    && orCond.Right is PrefixUnaryExpressionSyntax notComplete
                    && notComplete.IsKind(SyntaxKind.LogicalNotExpression)
                    && notComplete.Operand.ToString() == "_latestAttemptSnapshot.IsSingleApplyLatestWinsComplete");
            Assert.NotNull(epochGuardIf);
            Assert.Contains("PHASE179_ROS2_OWNERSHIP_FAIL", CollectStringLiterals(epochGuardIf.Statement));
            Assert.Contains(epochGuardIf.Statement.DescendantNodes().OfType<PostfixUnaryExpressionSyntax>(),
                u => u.IsKind(SyntaxKind.PostIncrementExpression) && u.Operand.ToString() == "ownershipFailureCount");
            Assert.Contains(epochGuardIf.Statement.DescendantNodes().OfType<ReturnStatementSyntax>(), r => r != null);
            Assert.Contains("TryCompleteAcceptanceAttempt", probeIds);
            Assert.Contains("IsSingleApplyLatestWinsComplete", probeIds);
            Assert.Contains("EndAttempt", probeIds);
            Assert.Contains("TryGet", probeIds);
            Assert.Contains(probeEditor.DescendantNodes().OfType<TryStatementSyntax>(), t => t.Finally != null);

            var probeStrings = CollectStringLiterals(probeEditor);
            foreach (var marker in new[]
            {
                "PHASE179_ROS2_OWNERSHIP_APPLIED",
                "PHASE179_ROS2_OWNERSHIP_NEXT_FRAME_READABLE",
                "PHASE179_ROS2_OWNERSHIP_BURST_ARMED",
                "PHASE179_ROS2_OWNERSHIP_BURST_LATEST",
                "PHASE179_ROS2_OWNERSHIP_DISABLE_ARMED",
                "PHASE179_ROS2_OWNERSHIP_DISABLE_CLEAN",
            })
            {
                Assert.Contains(marker, probeStrings);
            }

            var captureMethod = FindMethod(probeEditor, "CaptureManagerSessionPolicy");
            var captureIds = CollectIdentifiers(captureMethod);
            foreach (var member in new[]
            {
                "SubscriptionsEnabled",
                "SessionGeneration",
                "DefaultProvider",
                "WebSocketEncoding",
                "DefaultDeliveryPolicy",
                "Reliability",
                "Durability",
                "History",
                "Depth",
            })
            {
                Assert.Contains(member, captureIds);
            }
            var attachMethod = FindMethod(probeEditor, "AttachManagerSessionPolicyObserver");
            Assert.Contains("ActiveFoxRunSubscriptionSessionPolicy", CollectIdentifiers(attachMethod));
            Assert.Contains(attachMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression) && a.Left.ToString().EndsWith("FoxRunSubscriptionSessionChanged", StringComparison.Ordinal));
            var detachMethod = FindMethod(probeEditor, "DetachManagerSessionPolicyObserver");
            Assert.Contains(detachMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SubtractAssignmentExpression) && a.Left.ToString().EndsWith("FoxRunSubscriptionSessionChanged", StringComparison.Ordinal));
            Assert.Contains("DetachManagerSessionPolicyObserver", CollectIdentifiers(FindMethod(probeEditor, "OnDisable")));

            var armBurst = FindMethod(probeEditor, "ArmBurstAttempt");
            Assert.Contains("ArmAttempt", CollectIdentifiers(armBurst));
            Assert.Contains("Armed", CollectIdentifiers(armBurst));
            Assert.Contains("CopyAttemptSnapshot", CollectIdentifiers(armBurst));
            var emitBurst = FindMethod(probeEditor, "TryEmitBurstLatestMarker");
            Assert.Contains("SessionMatchesArmedToken", CollectIdentifiers(emitBurst));

            var observe = FindMethod(probeEditor, "ObserveGeneratedOwnedCopy");
            Assert.True(probeEditor.DescendantNodes().OfType<IfStatementSyntax>()
                .Count(s => s.Condition.ToString() == "CanEmitMarker") >= 6);
            var burstPendingPos = observe.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition.ToString() == "_burstCompletionPending").SpanStart;
            var fingerprintPos = observe.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .First(b => b.IsKind(SyntaxKind.EqualsExpression) && b.Left.ToString() == "currentFingerprint" && b.Right.ToString() == "_lastObservedFingerprint").SpanStart;
            var parsePos = observe.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "TryParseBurstValue").SpanStart;
            Assert.True(burstPendingPos < fingerprintPos && fingerprintPos < parsePos);

            var slotTree = ParseTree(AdapterRoot + "/Runtime/Native/FoxRun/FoxRunRos2OwnedLatestSlot.cs", R2fuEditorSymbols);
            Assert.Contains(slotTree.DescendantNodes().OfType<ParameterSyntax>(),
                p => p.Identifier.ValueText == "replacedPending" && p.Modifiers.Any(m => m.IsKind(SyntaxKind.OutKeyword)));
            Assert.Contains(slotTree.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "replacedPending" && a.Right.IsKind(SyntaxKind.TrueLiteralExpression));

            var sampleTree = ParseTree(AdapterRoot + "/Samples~/FoxRun ROS2 Native Subscribe/Phase179FoxRunRos2NativeSubscribe.cs", R2fuEditorSymbols);
            var sampleFieldTypes = sampleTree.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Select(f => f.Declaration.Type.ToString())
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("std_msgs.msg.String", sampleFieldTypes);
            Assert.Contains("geometry_msgs.msg.Twist", sampleFieldTypes);
            Assert.Contains("sensor_msgs.msg.Joy", sampleFieldTypes);
            Assert.Contains("sensor_msgs.msg.Imu", sampleFieldTypes);
            Assert.Equal(4, sampleTree.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Count(m => m.ToString() == "FoxRunRos2TransportProvider.IdValue"));
            Assert.Contains("CopyBounded", CollectIdentifiers(sampleTree));

            var acceptanceTree = ParseTree("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase179FoxRunRos2NativeSubscribeAcceptance.cs", R2fuEditorSymbols);
            var emitReady = FindMethod(acceptanceTree, "EmitReadyMarkerWhenRuntimeIsObserved");
            var emitReadyIds = CollectIdentifiers(emitReady);
            Assert.Contains("Ready", emitReadyIds);
            Assert.Contains("Receiving", emitReadyIds);
            Assert.Contains("_readyMarkerEmitted", emitReadyIds);
            var readyStateSkipIf = emitReady.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(s =>
                    s.Statement.DescendantNodesAndSelf().OfType<ContinueStatementSyntax>().Any()
                    && FlattenTopLevelLogicalOr(s.Condition).Any(d =>
                        d is BinaryExpressionSyntax andExpr
                        && andExpr.IsKind(SyntaxKind.LogicalAndExpression)
                        && andExpr.Left is BinaryExpressionSyntax neqReady
                        && neqReady.IsKind(SyntaxKind.NotEqualsExpression)
                        && neqReady.Left.ToString() == "snapshot.State"
                        && neqReady.Right.ToString() == "FoxRunRos2SubscriptionBindingState.Ready"
                        && andExpr.Right is BinaryExpressionSyntax neqReceiving
                        && neqReceiving.IsKind(SyntaxKind.NotEqualsExpression)
                        && neqReceiving.Left.ToString() == "snapshot.State"
                        && neqReceiving.Right.ToString() == "FoxRunRos2SubscriptionBindingState.Receiving"));
            Assert.NotNull(readyStateSkipIf);
            var observeString = FindMethod(acceptanceTree, "ObserveString");
            Assert.Contains(observeString.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is BinaryExpressionSyntax orCond
                    && orCond.IsKind(SyntaxKind.LogicalOrExpression)
                    && orCond.Right is BinaryExpressionSyntax eqSeq
                    && eqSeq.IsKind(SyntaxKind.EqualsExpression)
                    && eqSeq.Left.ToString() == "sequence"
                    && eqSeq.Right.ToString() == "total - 1"
                    && s.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                        .Any(inv => inv.Expression.ToString() == "EmitAppliedMarker"));
            var matchesPlayerString = FindMethod(acceptanceTree, "MatchesPlayerString");
            Assert.Contains(matchesPlayerString.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression)
                    && b.Left.ToString() == "sequence"
                    && b.Right.ToString() == "total - 1");
            var onEnable = FindMethod(acceptanceTree, "OnEnable");
            Assert.Contains(onEnable.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_readyRunToken"
                    && SyntaxFactory.AreEquivalent(
                        a.Right,
                        SyntaxFactory.ParseExpression("Guid.NewGuid().ToString(\"N\")")));
            Assert.Contains(emitReady.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Debug.Log"
                    && inv.ArgumentList.Arguments.Count >= 1
                    && CollectStringLiterals(inv.ArgumentList.Arguments[0].Expression)
                        .Any(s => s.Contains("PHASE179_ROS2_INBOUND_READY", StringComparison.Ordinal))
                    && inv.ArgumentList.Arguments[0].Expression.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Any(call => call.Expression.ToString() == "PlayerOrFallbackToken"
                            && call.ArgumentList.Arguments.Count == 1
                            && call.ArgumentList.Arguments[0].Expression.ToString() == "_readyRunToken"));
            var acceptanceStrings = CollectStringLiterals(acceptanceTree);
            foreach (var literal in new[]
            {
                "PHASE179_ROS2_INBOUND_READY",
                "PHASE179_ROS2_INBOUND_APPLIED",
                "PHASE179_ROS2_INBOUND_COMPLETE",
                "--phase179-player-auto-quit",
                "--phase179-token",
                "--phase179-player-burst-final-sequence",
            })
            {
                Assert.Contains(acceptanceStrings, s => s.Contains(literal, StringComparison.Ordinal));
            }
            var acceptanceIds = CollectIdentifiers(acceptanceTree);
            foreach (var id in new[]
            {
                "Quit",
                "TryParseBurstValue",
                "MaximumMarkerTextLength",
                "CopySafeText",
                "ContainsSensitiveMarkerText",
                "_activeCorrelationToken",
                "CaptureCorrelationToken",
                "ExtractCorrelationToken",
                "IsSafeCorrelationToken",
                "_readyRunToken",
                "PlayerOrFallbackToken",
            })
            {
                Assert.Contains(id, acceptanceIds);
            }
            Assert.DoesNotContain("CreateNode", acceptanceIds);

            var builderTree = ParseTree("Unity2Foxglove/Assets/Editor/ManualAcceptance/Phase179AcceptancePlayerBuilder.cs", R2fuEditorSymbols);
            var builderIds = CollectIdentifiers(builderTree);
            builderIds.UnionWith(CollectMethodNames(builderTree));
            foreach (var id in new[]
            {
                "PackageAssetPathToAbsolutePath",
                "ProjectAssetPathToAbsolutePath",
                "CleanupStaleSampleMetadataStaging",
                "IsRecognizedSampleMetadataStaging",
                "FileUtil",
                "DeleteAsset",
                "MoveGameObjectToScene",
                "ConfigureFoxRunTransports",
                "PackageInfo",
                "GetSceneByPath",
                "FindComponentsInScene",
                "AssetPathToGUID",
                "GenerateSampleMetadata",
                "SampleMetadataAssetPaths",
                "ValidateSampleMetadata",
            })
            {
                Assert.Contains(id, builderIds);
            }
            var createScene179 = FindMethod(builderTree, "CreateAcceptanceScene");
            Assert.Contains(createScene179.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EditorSceneManager.NewScene"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "NewSceneSetup.EmptyScene"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "NewSceneMode.Additive");
            var builderStrings = CollectStringLiterals(builderTree);
            Assert.Contains(builderStrings, s => s.Contains("Refusing to overwrite", StringComparison.Ordinal));
            Assert.Contains(builderStrings, s => s.Contains("Phase179FoxRunRos2NativeSubscribe.exe", StringComparison.Ordinal));
            Assert.DoesNotContain(builderTree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "AssetDatabase.ImportAsset"
                    && inv.ArgumentList.Arguments.Count >= 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "assetPath");
        }

        private static List<ExpressionSyntax> FlattenTopLevelLogicalOr(ExpressionSyntax expr)
        {
            var result = new List<ExpressionSyntax>();
            var stack = new Stack<ExpressionSyntax>();
            stack.Push(expr);
            while (stack.Count > 0)
            {
                var cur = stack.Pop();
                while (cur is ParenthesizedExpressionSyntax paren)
                    cur = paren.Expression;
                if (cur is BinaryExpressionSyntax bin && bin.IsKind(SyntaxKind.LogicalOrExpression))
                {
                    stack.Push(bin.Right);
                    stack.Push(bin.Left);
                }
                else
                {
                    result.Add(cur);
                }
            }
            return result;
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "Packages"))
                    && Directory.Exists(Path.Combine(dir.FullName, "Scripts")))
                {
                    return dir.FullName;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Repository root not found.");
        }

        private static string RepoPath(string relativePath)
            => Path.Combine(RepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static string ReadRepoText(string relativePath)
            => File.ReadAllText(RepoPath(relativePath));

        private static SyntaxNode ParseTree(string relativePath, string[] symbols = null)
        {
            var options = symbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(symbols);
            return CSharpSyntaxTree.ParseText(ReadRepoText(relativePath), options).GetRoot();
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string methodName)
        {
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == methodName);
            Assert.True(method != null, "Missing method: " + methodName);
            return method;
        }

        private static HashSet<string> CollectIdentifiers(SyntaxNode root)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in root.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
                names.Add(id.Identifier.ValueText);
            foreach (var gen in root.DescendantNodesAndSelf().OfType<GenericNameSyntax>())
                names.Add(gen.Identifier.ValueText);
            return names;
        }

        private static HashSet<string> CollectMethodNames(SyntaxNode root)
            => root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Select(m => m.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);

        private static HashSet<string> CollectFieldNames(SyntaxNode root)
            => root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables.Select(v => v.Identifier.ValueText))
                .ToHashSet(StringComparer.Ordinal);

        private static HashSet<string> CollectPropertyNames(SyntaxNode root)
            => root.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Select(p => p.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);

        private static HashSet<string> CollectTypeNames(SyntaxNode root)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
                names.Add(c.Identifier.ValueText);
            foreach (var s in root.DescendantNodes().OfType<StructDeclarationSyntax>())
                names.Add(s.Identifier.ValueText);
            foreach (var i in root.DescendantNodes().OfType<InterfaceDeclarationSyntax>())
                names.Add(i.Identifier.ValueText);
            return names;
        }

        private static HashSet<string> CollectStringLiterals(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);

        private static HashSet<string> CollectInvocations(SyntaxNode root)
            => root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Select(i => i.Expression.ToString())
                .ToHashSet(StringComparer.Ordinal);

        private static void RequireJsonArrayItems(JObject document, string propertyName, params string[] expected)
        {
            var items = (document[propertyName] as JArray ?? new JArray())
                .Values<string>()
                .ToHashSet(StringComparer.Ordinal);
            foreach (var item in expected)
                Assert.Contains(item, items);
        }
    }
}
