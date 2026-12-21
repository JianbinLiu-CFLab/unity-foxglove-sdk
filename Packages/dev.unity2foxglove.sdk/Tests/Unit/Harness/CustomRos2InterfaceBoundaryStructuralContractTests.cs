// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: AST and structured contract tests for custom ROS 2 DTO interface boundaries.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class CustomRos2InterfaceBoundaryStructuralContractTests
    {
        private const string CoreRoot = "Packages/dev.unity2foxglove.sdk";
        private const string AdapterRoot = "Packages/dev.unity2foxglove.ros2forunity";
        private const string StaticPkgRoot = "Packages/dev.unity2foxglove.foxrun.ros2.interfaces";
        private const string InteropScriptTestPath =
            "Scripts/smoke/ros2/regression_checks/test_custom_ros2_interop_script_contracts.py";
        private const string ExpectedInteropScriptTestSha256 =
            "bf5f71c6d11c15b818f29fd1bcb0edff9349cd94b36802ba6e9ac36df2e17903";

        private static readonly string[] R2fuEditorSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_EDITOR",
            "UNITY_EDITOR_WIN",
            "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
        };

        private static readonly string[] CustomEditorSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_EDITOR",
            "UNITY_EDITOR_WIN",
            "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
            "UNITY2FOXGLOVE_FOXRUN_CUSTOM_ROS2_INTERFACES",
        };

        private static readonly string[] CustomPlayerSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_STANDALONE_WIN",
            "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
            "UNITY2FOXGLOVE_FOXRUN_CUSTOM_ROS2_INTERFACES",
        };

        [Fact]
        public void DtoModelFallbackAndPackageBoundaryContracts()
        {
            var shapeTree = ParseTree(AdapterRoot + "/Editor/Native/FoxRun/FoxRunRos2CustomDtoShape.cs");
            var enumMembers = shapeTree.DescendantNodes().OfType<EnumMemberDeclarationSyntax>()
                .ToDictionary(m => m.Identifier.ValueText, m => m.EqualsValue?.Value.ToString() ?? string.Empty, StringComparer.Ordinal);
            Assert.Equal("1", enumMembers["PackagedRos2Message"]);
            Assert.Equal("2", enumMembers["CustomDto"]);

            var reflectionBuilder = ParseTree(AdapterRoot + "/Editor/Native/FoxRun/FoxRunReflectionRos2CustomDtoShapeBuilder.cs");
            var roslynBuilder = ParseTree(AdapterRoot + "/Editor/SourceGenerators/src/FoxRunRoslynRos2CustomDtoShapeBuilder.cs");
            Assert.Contains("OrderBy", CollectIdentifiers(reflectionBuilder));
            Assert.Contains("FoxRunRos2CustomDtoShape", CollectIdentifiers(reflectionBuilder));
            Assert.Contains("OrderBy", CollectIdentifiers(roslynBuilder));
            Assert.Contains("FoxRunRos2CustomDtoShape", CollectIdentifiers(roslynBuilder));

            var identityTree = ParseTree(AdapterRoot + "/Editor/Native/FoxRun/FoxRunRos2CustomIdentity.cs");
            var identityIds = CollectIdentifiers(identityTree);
            Assert.Contains("AppendLengthFramed", CollectMethodNames(identityTree));
            Assert.Contains("ToUpperInvariant", identityIds);
            Assert.Contains("Fnv1a64Hex", CollectMethodNames(identityTree));
            Assert.Contains(identityTree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString().EndsWith("Substring", StringComparison.Ordinal)
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "0"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "12");

            var validatorTree = ParseTree(AdapterRoot + "/Editor/SourceGenerators/src/Shared/Decomposed/FoxRunGenerationModelValidator/ValidationRules.cs");
            Assert.Contains("InvalidDirectionalTransportId", CollectIdentifiers(validatorTree));
            Assert.Contains("CanEncodingReachWebSocket", CollectIdentifiers(validatorTree));
            Assert.Contains("FoxRun Encoding applies only to the foxglove.websocket Provider.", CollectStringLiterals(validatorTree));

            var pipelineTree = ParseTree(AdapterRoot + "/Editor/SourceGenerators/src/FoxRunR2fuAnalyzerPipeline.cs");
            var providerConst = pipelineTree.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .FirstOrDefault(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "ProviderId"));
            Assert.NotNull(providerConst);
            Assert.Equal("unity2foxglove.r2fu",
                (providerConst.Declaration.Variables[0].Initializer.Value as LiteralExpressionSyntax)?.Token.ValueText);
            var pipelineIds = CollectIdentifiers(pipelineTree);
            Assert.Contains("SelectedForSubscribe", pipelineIds);
            Assert.Contains("SelectedForPublish", pipelineIds);
            Assert.Contains(pipelineTree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Ros2InputDispatchEmitter.EmitConditionalPartial");

            var r2fuDiagStrings = CollectStringLiterals(ParseTree(AdapterRoot + "/Editor/SourceGenerators/src/FoxRunR2fuDiagnostics.cs"));
            foreach (var id in new[] { "FOXR2F008", "FOXR2F009", "FOXR2F010", "FOXR2F011", "FOXR2F012", "FOXR2F013" })
                Assert.Contains(id, r2fuDiagStrings);

            var ifaceIdTree = ParseTree(AdapterRoot + "/Runtime/FoxRunRos2InterfaceIdentity.cs");
            var pkgIdField = ifaceIdTree.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .FirstOrDefault(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "UnityPackageId"));
            Assert.NotNull(pkgIdField);
            Assert.Equal("dev.unity2foxglove.foxrun.ros2.interfaces",
                (pkgIdField.Declaration.Variables[0].Initializer.Value as LiteralExpressionSyntax)?.Token.ValueText);
            var ifaceMethods = CollectMethodNames(ifaceIdTree);
            Assert.Contains("BuildRosPackageName", ifaceMethods);
            Assert.Contains("TryParseRosPackageRevision", ifaceMethods);

            var writerTree = ParseTree(AdapterRoot + "/Editor/Native/FoxRun/FoxRunRos2InterfacePackageWriter.cs", R2fuEditorSymbols);
            var writerStrings = CollectStringLiterals(writerTree);
            Assert.Contains("build", writerStrings);
            Assert.Contains("phase181", writerStrings);
            Assert.Contains("interface-generation", writerStrings);
            Assert.Contains("RestoreBackup", CollectIdentifiers(writerTree));
            Assert.Contains(writerTree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "File.Replace");

            var preflightTree = ParseTree(AdapterRoot + "/Editor/Native/FoxRun/FoxRunRos2InterfacePackagePreflight.cs", R2fuEditorSymbols);
            var preflightComments = preflightTree.DescendantTrivia(descendIntoTrivia: true)
                .Where(t => t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
                .Select(t => t.ToString())
                .ToArray();
            Assert.Contains(preflightComments, c => c.Contains("intentionally does not share", StringComparison.Ordinal));

            var commandTree = ParseTree(AdapterRoot + "/Editor/Native/FoxRun/FoxRunRos2InterfacePackageCommand.cs", R2fuEditorSymbols);
            var commandStrings = CollectStringLiterals(commandTree);
            Assert.Contains("--check", commandStrings);
            Assert.Contains("--generate", commandStrings);
            Assert.Contains("--next-revision", commandStrings);
            var commandIds = CollectIdentifiers(commandTree);
            Assert.Contains("ExecuteFromCommandLine", CollectMethodNames(commandTree));
            Assert.Contains("CollectReflectionGenerationModelForTransportProviders", commandIds);
            Assert.Contains("ValidateFromMenu", CollectMethodNames(commandTree));
            Assert.Contains("OpenSourcePackageFromMenu", CollectMethodNames(commandTree));
            Assert.Contains(commandTree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EditorApplication.Exit");

            var lockJson = JObject.Parse(ReadRepoText(StaticPkgRoot + "/RuntimeSupport/foxrun-ros2-interface-lock.json"));
            Assert.Equal(1, lockJson.Value<int>("lockSchemaVersion"));
            var rosPackageName = lockJson.Value<string>("rosPackageName");
            Assert.False(string.IsNullOrWhiteSpace(rosPackageName));
            Assert.False(string.IsNullOrWhiteSpace(lockJson.Value<string>("interfaceDigest")));
            var cmakeCalls = ParseCmakeCalls(StaticPkgRoot + "/Ros2Package~/CMakeLists.txt");
            Assert.Contains("project", cmakeCalls.Keys);
            Assert.Equal(rosPackageName, cmakeCalls["project"]);
            Assert.Contains("rosidl_generate_interfaces", cmakeCalls.Keys);

            var rendererTree = ParseTree(AdapterRoot + "/Editor/Native/FoxRun/FoxRunRos2InterfacePackageRenderer.cs", R2fuEditorSymbols);
            Assert.Contains(rendererTree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "FoxRunRos2InterfaceIdentity.BuildEnvelopeMessageName");
            var rendererIds = CollectIdentifiers(rendererTree);
            Assert.Contains("CanonicalIdentity", rendererIds);
            Assert.Contains("PayloadIdentity", rendererIds);

            Assert.Equal(ExpectedInteropScriptTestSha256, ComputeNormalizedSha256(InteropScriptTestPath));
        }

        [Fact]
        public void TypesupportActivationPreflightAndSnapshotContracts()
        {
            var selMain = ParseTree(AdapterRoot + "/Editor/Ros2ForUnityRuntimeSelection.cs", R2fuEditorSymbols);
            var selSession = ParseTree(AdapterRoot + "/Editor/Decomposed/Ros2ForUnityRuntimeSelection/SessionAndCommunication.cs", R2fuEditorSymbols);
            var selRestart = ParseTree(AdapterRoot + "/Editor/Decomposed/Ros2ForUnityRuntimeSelection/RestartAndEnvironment.cs", R2fuEditorSymbols);
            Assert.Contains("CustomTypesupportPackagePrefix", CollectIdentifiers(selMain));
            Assert.Contains("SwitchActiveCustomTypesupportPackage", CollectMethodNames(selMain));
            Assert.Contains("SessionCustomTypesupportIdentityKey", CollectFieldNames(selMain));
            Assert.Contains("BuildCleanRestartPath", CollectMethodNames(selRestart));
            Assert.Contains("GetCustomTypesupportRequiringEditorRestart", CollectMethodNames(selRestart));

            var defineTree = ParseTree(AdapterRoot + "/Editor/Ros2ForUnityRuntimeDefineInstaller.cs", R2fuEditorSymbols);
            Assert.Contains("GetActiveCustomTypesupportSelection", CollectIdentifiers(defineTree));
            Assert.Contains(defineTree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "RemoveSymbol"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "Ros2ForUnityRuntimeSelection.CustomTypesupportCompileSymbol");

            var guardTree = ParseTree(AdapterRoot + "/Editor/Ros2ForUnityRuntimePlayModeGuard.cs", R2fuEditorSymbols);
            Assert.Contains("GetActiveCustomTypesupportSelection", CollectIdentifiers(guardTree));
            Assert.Contains("GetCustomTypesupportRequiringEditorRestart", CollectIdentifiers(guardTree));
            Assert.Contains(CollectStringLiterals(guardTree), s => s.Contains("custom ROS2 typesupport is not ready", StringComparison.Ordinal));

            var preflightTree = ParseTree(AdapterRoot + "/Editor/Ros2ForUnityCustomTypesupportPreflight.cs", R2fuEditorSymbols);
            var preflightIds = CollectIdentifiers(preflightTree);
            var preflightEnums = preflightTree.DescendantNodes().OfType<EnumMemberDeclarationSyntax>()
                .Select(m => m.Identifier.ValueText)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var state in new[]
            {
                "NotRequired", "MissingSource", "StaleSource", "MissingAddOn", "MultipleAddOns",
                "DistributionMismatch", "DigestMismatch", "InvalidManifest", "InvalidInventory",
                "MissingManagedType", "MissingCatalog", "DuplicateCatalog", "UnsupportedRmw", "Settling", "Ready",
            })
            {
                Assert.True(preflightEnums.Contains(state) || preflightIds.Contains(state), "Missing state: " + state);
            }

            var discoveryTree = ParseTree(AdapterRoot + "/Editor/Ros2ForUnityCustomTypesupportDiscovery.cs", R2fuEditorSymbols);
            Assert.Contains("InvalidateCache", CollectMethodNames(discoveryTree));
            Assert.DoesNotContain(discoveryTree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Client.Resolve");

            var inspectorTree = ParseTree(AdapterRoot + "/Editor/FoxRunRos2CustomTypesupportInspector.cs", R2fuEditorSymbols);
            var inspectorStrings = CollectStringLiterals(inspectorTree);
            foreach (var label in new[]
            {
                "Custom FoxRun ROS 2 Interface",
                "Install and Select Matching Typesupport Add-On",
                "Generate ROS2 Interface Source Package",
                "Validate ROS2 Interface Source Package",
                "Open ROS2 Interface Source Package",
            })
            {
                Assert.Contains(inspectorStrings, s => s.Contains(label, StringComparison.Ordinal));
            }
            var inspectorIds = CollectIdentifiers(inspectorTree);
            Assert.Contains("FilterCandidatesForRuntime", inspectorIds);
            Assert.Contains("RosDistro", inspectorIds);
            Assert.Contains("Platform", inspectorIds);
            var drawAddOn = FindMethod(inspectorTree, "DrawAddOnSelection");
            var blockedLocal = drawAddOn.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .FirstOrDefault(v => v.Identifier.ValueText == "selectionChangeBlocked" && v.Initializer != null);
            Assert.NotNull(blockedLocal);
            var blockedDisjuncts = FlattenTopLevelLogicalOr(blockedLocal.Initializer.Value)
                .Select(e => e.ToString())
                .ToList();
            Assert.Contains("EditorApplication.isPlayingOrWillChangePlaymode", blockedDisjuncts);
            Assert.Contains("EditorApplication.isCompiling", blockedDisjuncts);
            Assert.Contains("EditorApplication.isUpdating", blockedDisjuncts);
            Assert.Contains("Ros2ForUnityInteractiveSelectionCoordinator.HasPending", blockedDisjuncts);
            Assert.Contains(drawAddOn.DescendantNodes().OfType<UsingStatementSyntax>(),
                u => u.Expression is ObjectCreationExpressionSyntax oc
                    && oc.Type.ToString() == "EditorGUI.DisabledScope"
                    && oc.ArgumentList != null
                    && oc.ArgumentList.Arguments.Count == 1
                    && oc.ArgumentList.Arguments[0].Expression.ToString() == "selectionChangeBlocked"
                    && u.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                        .Any(inv => inv.Expression.ToString() == "GUILayout.Button"
                            && inv.ArgumentList.Arguments.Count == 1
                            && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                            && lit.IsKind(SyntaxKind.StringLiteralExpression)
                            && lit.Token.ValueText == "Install and Select Matching Typesupport Add-On"));
            Assert.Contains(inspectorTree.DescendantNodes().OfType<CatchDeclarationSyntax>(),
                c => c.Type.ToString() == "InvalidOperationException");
            Assert.Contains(inspectorTree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Ros2ForUnityEditorDiagnostics.ReportSelectorFailure");
            Assert.DoesNotContain("PendingAddOnByProject", inspectorIds);
            Assert.DoesNotContain("packages-lock.json", inspectorStrings);

            var drawerTree = ParseTree(AdapterRoot + "/Editor/Native/FoxRunR2fuProviderDrawer.cs", R2fuEditorSymbols);
            var drawerIds = CollectIdentifiers(drawerTree);
            foreach (var id in new[]
            {
                "IFoxRunTransportProviderDrawer",
                "FoxRunRos2CustomTypesupportInspector",
                "DrawCustomTypesupportPreflight",
                "CollectReflectionGenerationModelForTransportProviders",
                "GeneratesRos2NativeRegistration",
                "CustomDto",
                "Ros2CustomDtoShape",
                "PayloadIdentity",
                "DirectionalPolicyLabel",
                "FoxRunRos2TransportProvider",
                "PrefabUtility",
                "RecordPrefabInstancePropertyModifications",
                "MarkSceneDirty",
                "CollectCustomTypesupportContracts",
                "BuildEnvelopeMessageName",
            })
            {
                Assert.Contains(id, drawerIds);
            }
            Assert.Contains(drawerTree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "FoxRunTransportProviderDrawerRegistry.Register");
            Assert.Contains(drawerTree.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.Expression.ToString() == "Undo" && m.Name.Identifier.ValueText == "AddComponent");
            Assert.Contains(drawerTree.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "provider == null");
            Assert.Contains(drawerTree.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "FoxRunR2fuTopicMember.Create");

            var codeGenTree = ParseTree(CoreRoot + "/Editor/FoxRun/FoxrunCodeGenerator.cs");
            var snapshot = codeGenTree.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "CollectReflectionGenerationModelForTransportProviders"
                    && m.ParameterList.Parameters.Count == 1);
            var snapshotIds = CollectIdentifiers(snapshot);
            Assert.Contains("ScanFoxRunMembers", snapshotIds);
            Assert.Contains("LowerReflectionMembers", snapshotIds);
            Assert.Contains("ValidateGenerationModel", snapshotIds);
            Assert.DoesNotContain("WriteManifestFiles", snapshotIds);
            Assert.DoesNotContain("WriteSchemaInfoFiles", snapshotIds);
            Assert.DoesNotContain("WriteDescriptorFile", snapshotIds);
            var scanLocal = snapshot.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .FirstOrDefault(v => v.Identifier.ValueText == "scan" && v.Initializer != null);
            Assert.NotNull(scanLocal);
            var scanBranch = scanLocal.Initializer.Value as ConditionalExpressionSyntax;
            Assert.NotNull(scanBranch);
            Assert.Equal("requireComplete", scanBranch.Condition.ToString());
            Assert.True(IsNamedBoolCall(scanBranch.WhenTrue, "ScanFoxRunMembers", "ignoreReflectionTypeLoadExceptions", false));
            Assert.True(IsNamedBoolCall(scanBranch.WhenFalse, "ScanFoxRunMembers", "ignoreReflectionTypeLoadExceptions", true));
            Assert.Contains(snapshot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => IsNamedBoolCall(inv, "ValidateGenerationModel", "logWarnings", false));
            var validateModel = FindMethod(codeGenTree, "ValidateGenerationModel");
            Assert.Contains(validateModel.ParameterList.Parameters,
                p => p.Identifier.ValueText == "logWarnings" && p.Default != null && p.Default.Value.IsKind(SyntaxKind.TrueLiteralExpression));
        }

        [Fact]
        public void TypedTransportAcceptanceAndBatchSelectionContracts()
        {
            var hostTree = ParseTree(AdapterRoot + "/Runtime/Native/FoxRun/FoxRunRos2CustomNativeTransportHost.cs", R2fuEditorSymbols);
            var hostMethods = CollectMethodNames(hostTree);
            Assert.Contains("TryAcquireSubscriptionBackend", hostMethods);
            Assert.Contains("TryAcquirePublisherBackend", hostMethods);
            Assert.Contains("ReleaseLease", hostMethods);
            Assert.Contains(CollectStringLiterals(hostTree), s => s.Contains("unity2foxglove_foxrun_custom", StringComparison.Ordinal));

            var pubHubApp = ParseTree(AdapterRoot + "/Runtime/Native/FoxRun/Decomposed/FoxRunRos2CustomPublisherHub/FoxRunRos2CustomPublisherHub.Application.cs", R2fuEditorSymbols);
            var pubHubReg = ParseTree(AdapterRoot + "/Runtime/Native/FoxRun/Decomposed/FoxRunRos2CustomPublisherHub/FoxRunRos2CustomPublisherHub.Registration.cs", R2fuEditorSymbols);
            Assert.Contains("IFoxRunRos2CustomPublisherSource", CollectIdentifiers(pubHubApp));
            var regText = pubHubReg.ToFullString();
            var resolveQosPos = pubHubReg.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString().EndsWith(".ResolveQos", StringComparison.Ordinal)).SpanStart;
            var resolveTopologyPos = pubHubReg.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "ShouldRegisterNativePublisher").SpanStart;
            var readinessPos = pubHubReg.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .First(m => m.ToString() == "readiness.IsReady").SpanStart;
            var acquirePos = pubHubReg.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString().EndsWith("TryAcquirePublisherBackend", StringComparison.Ordinal)).SpanStart;
            var beginPos = pubHubReg.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "FoxRunRos2CustomOriginRegistry.BeginPublisher").SpanStart;
            Assert.True(resolveQosPos < resolveTopologyPos && resolveTopologyPos < readinessPos && readinessPos < acquirePos && acquirePos < beginPos);

            var pubBinding = ParseTree(AdapterRoot + "/Runtime/Native/FoxRun/FoxRunRos2CustomPublisherBinding.cs", R2fuEditorSymbols);
            var pubIds = CollectIdentifiers(pubBinding);
            Assert.Contains("FoxTopicBus", pubIds);
            Assert.Contains("FoxRunRos2CustomSequenceSource", pubIds);
            Assert.Contains("CreateContext", pubIds);
            Assert.Contains(pubBinding.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_bus.SubscribeResult");
            var stopMethod = FindMethod(pubBinding, "Stop");
            var stopUnsub = stopMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "_bus.UnsubscribeResult").SpanStart;
            var stopRetry = stopMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "TryRetryCleanup").SpanStart;
            Assert.True(stopUnsub < stopRetry);
            var retryMethod = FindMethod(pubBinding, "TryRetryCleanupCore");
            var stopRemove = retryMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "TryRemovePublisher").SpanStart;
            var stopDetach = retryMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "Interlocked.CompareExchange").SpanStart;
            var stopRelease = retryMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "TryReleaseNodeOwnership").SpanStart;
            Assert.True(stopRemove < stopDetach && stopDetach < stopRelease);
            var removeMethod = FindMethod(pubBinding, "TryRemovePublisher");
            var removePos = removeMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "_backend.RemovePublisher").SpanStart;
            var recoverablePos = removeMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "FoxRunRos2NativeExceptionPolicy.IsRecoverable").SpanStart;
            Assert.True(removePos < recoverablePos);

            var subBindingApp = ParseTree(AdapterRoot + "/Runtime/Native/FoxRun/Decomposed/FoxRunRos2SubscriptionBinding/FoxRunRos2SubscriptionBinding.Application.cs", R2fuEditorSymbols);
            var subBindingAcc = ParseTree(AdapterRoot + "/Runtime/Native/FoxRun/Decomposed/FoxRunRos2SubscriptionBinding/FoxRunRos2SubscriptionBinding.Acceptance.cs", R2fuEditorSymbols);
            Assert.Contains("_dropBeforeApply", CollectIdentifiers(subBindingApp));
            Assert.Contains("SameOriginDropCount", CollectIdentifiers(subBindingAcc));
            Assert.Contains(subBindingApp.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_slot.TryApplyLatest");
            Assert.Contains(subBindingApp.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null && r.Expression.ToString() == "FoxRunRos2PendingDecision.Drop");

            var mapperMap = ParseTree(AdapterRoot + "/Editor/Native/FoxRun/Decomposed/Ros2CustomDtoMapperEmitter/Ros2CustomDtoMapperEmitter.Mapping.cs", R2fuEditorSymbols);
            var mapperStrings = CollectStringLiterals(mapperMap);
            Assert.Contains(mapperStrings, s => s.Contains("FoxRunRos2CustomEnvelopeTimestamp.TryFromUnixNanoseconds", StringComparison.Ordinal));
            Assert.Contains(mapperStrings, s => s.Contains("__FoxRunRos2CustomDisposeEnvelope", StringComparison.Ordinal));
            var publishEmitter = ParseTree(AdapterRoot + "/Editor/Native/FoxRun/Ros2CustomPublishEmitter.cs", R2fuEditorSymbols);
            Assert.Contains(CollectStringLiterals(publishEmitter), s => s.Contains("__FoxRunRos2CustomMapDtoToEnvelope", StringComparison.Ordinal));

            var logHubTree = ParseTree(CoreRoot + "/Runtime/Components/FoxRun/FoxgloveLogHub.cs");
            var logHubPub = ParseTree(CoreRoot + "/Runtime/Components/FoxRun/Decomposed/FoxgloveLogHub/PublishingAndEncoding.cs");
            var logHubSel = ParseTree(CoreRoot + "/Runtime/Components/FoxRun/Decomposed/FoxgloveLogHub/TransportSelection.cs");
            var logHubTypes = CollectTypeNames(logHubTree);
            Assert.Contains("IFoxgloveTopicBusSource", logHubTypes);
            Assert.Contains("IFoxgloveTopicSinkSource", logHubTypes);
            Assert.Contains("SelectsWebSocket", CollectMethodNames(logHubSel));
            Assert.Contains(logHubPub.DescendantNodes().OfType<SingleVariableDesignationSyntax>(),
                v => v.Identifier.ValueText == "busSource");
            Assert.Contains(logHubPub.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Expression.ToString() == "busSource"
                    && ma.Name.Identifier.ValueText == "FoxgloveLog_PublishToBus");

            var providerTree = ParseTree(AdapterRoot + "/Runtime/Native/FoxRun/FoxRunRos2TransportProvider.cs", R2fuEditorSymbols);
            Assert.Contains("FoxRunRos2CustomPublisherHub", CollectIdentifiers(providerTree));
            Assert.Contains("FoxRunRos2SubscriptionHub", CollectIdentifiers(providerTree));
            Assert.Contains(CollectStringLiterals(providerTree), s => s.Contains("not untyped byte payloads", StringComparison.Ordinal));

            var sampleSrc = AdapterRoot + "/Samples~/FoxRun Custom ROS2 Interface/Phase181FoxRunCustomRos2Interface.cs";
            var sampleImp = "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/FoxRun Custom ROS2 Interface/Phase181FoxRunCustomRos2Interface.cs";
            foreach (var rel in new[] { sampleSrc, sampleImp })
            {
                var tree = ParseTree(rel, CustomEditorSymbols);
                var ids = CollectIdentifiers(tree);
                Assert.Contains("Publish", ids);
                Assert.Contains("Subscribe", ids);
                Assert.Contains("PublishAndSubscribe", ids);
                Assert.Contains("PublishTransportIds", ids);
                Assert.Contains("SubscribeTransportId", ids);
                Assert.Contains("FoxgloveWebSocketTransport", ids);
                Assert.Contains("JSON", ids);
                Assert.Contains("NativeInputPort", CollectPropertyNames(tree));
                Assert.Contains("_nativeInputWebSocketOutput", CollectFieldNames(tree));
                Assert.Contains("_inputPort", CollectFieldNames(tree));
            }
            var impTypes = CollectTypeNames(ParseTree(sampleImp, CustomEditorSymbols));
            Assert.Contains("Phase181State", impTypes);
            Assert.Contains("Phase181NestedState", impTypes);

            var accPath = "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase181FoxRunCustomRos2InterfaceAcceptance.cs";
            var accEditor = ParseTree(accPath, CustomEditorSymbols);
            var accPlayer = ParseTree(accPath, CustomPlayerSymbols);
            var accNoCustom = ParseTree(accPath, new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN" });
            Assert.Contains(CollectStringLiterals(accPlayer), s => s.Contains("PHASE181_CUSTOM_ROS2_READY", StringComparison.Ordinal));
            var accStrings = CollectStringLiterals(accEditor);
            accStrings.UnionWith(CollectStringLiterals(accNoCustom));
            foreach (var marker in new[]
            {
                "PHASE181_CUSTOM_ROS2_READY",
                "PHASE181_CUSTOM_INTERFACE_READY",
                "PHASE181_CUSTOM_ROS2_PUBLISHED",
                "PHASE181_CUSTOM_ROS2_APPLIED",
                "PHASE181_CUSTOM_ROS2_SAME_ORIGIN_DROPPED",
                "PHASE181_CUSTOM_ROS2_PASS",
                "PHASE181_CUSTOM_ROS2_FAIL",
                "PHASE181_CUSTOM_ROS2_UNAVAILABLE",
            })
            {
                Assert.Contains(accStrings, s => s.Contains(marker, StringComparison.Ordinal));
            }
            var accIds = CollectIdentifiers(accEditor);
            foreach (var id in new[]
            {
                "FoxRunRos2SubscriptionAcceptanceDiagnostics",
                "GenerateRunToken",
                "IsCorrelatedInitialPayload",
                "IsNullEmptyRemotePayload",
                "_correlatedSubscribeApplied",
                "_correlatedBidirectionalFinalApplied",
            })
            {
                Assert.Contains(id, accIds);
            }
            Assert.Contains("InputPort", CollectPropertyNames(accEditor));
            var emitMarker = FindMethod(accEditor, "EmitMarker");
            var markerFieldsVar = emitMarker.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .FirstOrDefault(v => v.Identifier.ValueText == "markerFields" && v.Initializer != null);
            Assert.NotNull(markerFieldsVar);
            Assert.True(SyntaxFactory.AreEquivalent(
                markerFieldsVar.Initializer.Value,
                SyntaxFactory.ParseExpression("boundedFields + \" token=\" + SanitizeToken(_runToken)")));
            Assert.Contains(emitMarker.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Debug.Log"
                    && inv.ArgumentList.Arguments.Count == 2
                    && SyntaxFactory.AreEquivalent(
                        inv.ArgumentList.Arguments[0].Expression,
                        SyntaxFactory.ParseExpression("marker + \" \" + markerFields"))
                    && inv.ArgumentList.Arguments[1].Expression.IsKind(SyntaxKind.ThisExpression));
            Assert.DoesNotContain(accEditor.DescendantNodes().OfType<UsingDirectiveSyntax>(),
                u => u.Name.ToString() == "ROS2" || u.Name.ToString().StartsWith("ROS2.", StringComparison.Ordinal));
            Assert.Contains(accNoCustom.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "Phase181State"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_inputPort")
                    && f.AttributeLists.SelectMany(al => al.Attributes).Any(a => a.Name.ToString() == "FoxRun"));
            Assert.Contains(accNoCustom.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "InputPort"
                    && p.Type.ToString() == "Phase181State"
                    && p.ExpressionBody != null
                    && p.ExpressionBody.Expression.ToString() == "_inputPort");

            var builderTree = ParseTree("Unity2Foxglove/Assets/Editor/ManualAcceptance/Phase181CustomRos2InterfacePlayerBuilder.cs", CustomEditorSymbols);
            var builderIds = CollectIdentifiers(builderTree);
            builderIds.UnionWith(CollectMethodNames(builderTree));
            foreach (var id in new[]
            {
                "CreateAcceptanceScene",
                "BuildWindowsStandalone64",
                "EnsurePathWithinBuildRoot",
                "PlayerEnvironmentKeys",
                "ResolveStaticInterfaceLock",
            })
            {
                Assert.Contains(id, builderIds);
            }
            var createScene181 = FindMethod(builderTree, "CreateAcceptanceScene");
            var sceneModeVar = createScene181.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .FirstOrDefault(v => v.Identifier.ValueText == "sceneMode" && v.Initializer != null);
            Assert.NotNull(sceneModeVar);
            Assert.True(SyntaxFactory.AreEquivalent(
                sceneModeVar.Initializer.Value,
                SyntaxFactory.ParseExpression("Application.isBatchMode ? NewSceneMode.Single : NewSceneMode.Additive")));
            Assert.Contains(createScene181.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EditorSceneManager.NewScene"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "NewSceneSetup.EmptyScene"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "sceneMode");
            var builderStrings = CollectStringLiterals(builderTree);
            Assert.Contains("--phase181-custom-ros2-player-auto-quit", builderStrings);
            Assert.Contains("UNITY2FOXGLOVE_FOXRUN_INTERFACE_DIGEST", builderStrings);

            var batchProbe = ParseTree("Unity2Foxglove/Assets/Editor/ManualAcceptance/Phase181BatchModeCustomRos2InteropProbe.cs", CustomEditorSymbols);
            var probeIds = CollectIdentifiers(batchProbe);
            Assert.Contains("Phase181BatchModeCustomRos2InteropProbe", CollectTypeNames(batchProbe));
            Assert.Contains("MaximumPlayEntryRetries", probeIds);
            Assert.Contains("ExitPlaymode", probeIds);
            Assert.Contains("Exit", probeIds);
            Assert.Contains("PHASE181_CUSTOM_ROS2_SAME_ORIGIN_DROPPED", CollectStringLiterals(batchProbe));
            Assert.Contains("PHASE181_BATCH_CUSTOM_ROS2_PROBE_PLAY_RETRY", CollectStringLiterals(batchProbe));
            Assert.DoesNotContain(batchProbe.DescendantNodes().OfType<UsingDirectiveSyntax>(),
                u => u.Name.ToString() == "ROS2" || u.Name.ToString().StartsWith("ROS2.", StringComparison.Ordinal));

            var pluginBuilder = ParseTree("Unity2Foxglove/Assets/Editor/Phase181TypesupportPluginImporterBuilder.cs", R2fuEditorSymbols);
            var genImporter = FindMethod(pluginBuilder, "GeneratePluginImporter");
            var pluginVars = genImporter.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Where(v => v.Initializer != null)
                .ToDictionary(v => v.Identifier.ValueText, v => v.Initializer.Value, StringComparer.Ordinal);
            Assert.True(pluginVars.TryGetValue("stageFileName", out var stageFileNameInit));
            Assert.True(SyntaxFactory.AreEquivalent(
                stageFileNameInit,
                SyntaxFactory.ParseExpression("Path.GetFileName(uniqueFolder) + \"_\" + Path.GetFileName(input)")));
            Assert.True(pluginVars.TryGetValue("stageAssetPath", out var stageAssetPathInit));
            Assert.True(SyntaxFactory.AreEquivalent(
                stageAssetPathInit,
                SyntaxFactory.ParseExpression("uniqueFolder + \"/\" + stageFileName")));

            var batchSel = ParseTree(AdapterRoot + "/Editor/Phase181Ros2RuntimeBatchSelection.cs", R2fuEditorSymbols);
            var batchMethods = CollectMethodNames(batchSel);
            Assert.Contains("SelectFromCommandLine", batchMethods);
            var batchStrings = CollectStringLiterals(batchSel);
            Assert.Contains("-phase181Ros2Distro", batchStrings);
            Assert.Contains("-phase181Ros2CommunicationMode", batchStrings);
            var batchIds = CollectIdentifiers(batchSel);
            Assert.Contains("Ros2ForUnityCustomTypesupportSelectionTransaction", batchIds);
            Assert.Contains("SetCommunicationMode", batchIds);
            Assert.Contains("Resolve", batchIds);
            Assert.Contains("registeredPackages", batchIds);
            Assert.Contains("FindForPackageName", batchIds);
            Assert.Contains("InitializeOnLoadMethod", batchIds);
            Assert.Contains("ReconcileCompileSymbolForEditor", batchIds);
            Assert.Contains(batchSel.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "SessionState.SetString");
            Assert.Contains(batchSel.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EditorApplication.Exit"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "0");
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

        private static bool IsNamedBoolCall(ExpressionSyntax expr, string methodName, string argName, bool expectedValue)
        {
            if (expr is not InvocationExpressionSyntax inv || inv.Expression.ToString() != methodName)
                return false;
            var expectedKind = expectedValue ? SyntaxKind.TrueLiteralExpression : SyntaxKind.FalseLiteralExpression;
            return inv.ArgumentList.Arguments.Any(a =>
                a.NameColon != null
                && a.NameColon.Name.Identifier.ValueText == argName
                && a.Expression.IsKind(expectedKind));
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

        private static string ComputeNormalizedSha256(string relativePath)
        {
            var normalized = ReadRepoText(relativePath).Replace("\r\n", "\n");
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(normalized)))
                .Replace("-", string.Empty)
                .ToLowerInvariant();
        }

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

        private static Dictionary<string, string> ParseCmakeCalls(string relativePath)
        {
            var calls = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var raw in ReadRepoText(relativePath).Split(new[] { "\r\n", "\n" }, StringSplitOptions.None))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                    continue;
                var open = line.IndexOf('(');
                if (open <= 0)
                    continue;
                var name = line.Substring(0, open).Trim();
                var close = line.IndexOf(')', open + 1);
                var arg = close > open ? line.Substring(open + 1, close - open - 1).Trim() : string.Empty;
                if (!calls.ContainsKey(name))
                    calls.Add(name, arg);
            }
            return calls;
        }
    }
}
