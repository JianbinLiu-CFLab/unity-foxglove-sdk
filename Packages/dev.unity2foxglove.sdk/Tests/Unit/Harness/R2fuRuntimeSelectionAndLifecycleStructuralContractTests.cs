// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, XML, and JSON structural contracts for Phase 163-32, 163-31, 163-20, and 163-27 R2FU runtime selection and lifecycle boundaries.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class R2fuRuntimeSelectionAndLifecycleStructuralContractTests
    {
        private const string BuilderCiTestPath = "Scripts/smoke/ros2/regression_checks/test_r2fu_builder_and_ci_contracts.py";
        private const string BuilderCiTestModule = "Scripts.smoke.ros2.regression_checks.test_r2fu_builder_and_ci_contracts";
        private const string BuilderCiTestSha256 = "8336839b0f2488715b4863ab09bed41e15ade2347fc89e4ad4f95413c7e8d1fc";

        private const string SelectorPath = "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs";
        private const string InspectorPath = "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelectorInspector.cs";
        private const string CapabilityPath = "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeCapabilityModel.cs";
        private const string GuardPath = "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimePlayModeGuard.cs";
        private const string LyricalRuntimePath = "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs";
        private const string LyricalComponentPath = "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/ROS2UnityComponent.cs";
        private const string JazzyRuntimePath = "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs";
        private const string JazzyComponentPath = "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2UnityComponent.cs";
        private const string JazzyCorePath = "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/ROS2UnityCore.cs";
        private const string CsprojPath = "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj";

        private static readonly string[] EditorSymbols = { "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };
        private static readonly string[] StandaloneSymbols = { "UNITY_STANDALONE_WIN", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };

        [Fact]
        public void Phase163_32LyricalRuntimeSelectionContracts()
        {
            var selector = ParseCSharp(SelectorPath, EditorSymbols);
            var inspector = ParseCSharp(InspectorPath, EditorSymbols);
            var capabilities = ParseCSharp(CapabilityPath, EditorSymbols);
            var guard = ParseCSharp(GuardPath, EditorSymbols);
            var lyricalRt = ParseCSharp(LyricalRuntimePath, EditorSymbols);
            var lyricalComp = ParseCSharp(LyricalComponentPath, EditorSymbols);
            var lyricalVal = ParseCSharp("Packages/dev.unity2foxglove.sdk/Tests/Runtime/R2fuLyricalRuntimePackageValidation.cs");

            Assert.DoesNotContain(selector.Usings, u => u.Name?.ToString() == "System.Text.RegularExpressions");
            var removeDeps = GetMethod(selector, "RemoveRuntimePackageDependencies");
            AssertInvokedMethod(removeDeps, "ReadManifestJson");
            AssertInvokedMethod(removeDeps, "Properties", receiver: "dependencies");
            AssertInvokedMethod(removeDeps, "Remove", receiver: "property");

            var addDep = GetMethod(selector, "AddRuntimePackageDependency");
            Assert.Contains(addDep.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                oc => oc.Type.ToString() == "JProperty" && oc.ArgumentList?.Arguments[0].ToString() == "packageName");
            AssertInvokedMethod(addDep, "AddAfterSelf", receiver: "anchor");
            AssertHasStringLiteralContaining(addDep, "dependencies object is empty");
            AssertNoInvokedMethod(addDep, "Add", receiver: "lines");

            AssertInvokedMethod(selector, "SerializeManifest");
            AssertInvokedMethod(selector, "DetectLineEnding");
            AssertMemberAccess(selector, "Newtonsoft.Json.Formatting.Indented");

            var getter = GetMethod(selector, "GetCommunicationModeForRuntime");
            var setter = GetMethod(selector, "SetCommunicationMode");
            AssertInvokedMethodWithArg(getter, "GetCommunicationModeSettingsKey", "runtime");
            AssertIdentifierToken(getter, "CommunicationModeEditorUserSettingsKey");
            AssertInvokedMethodWithArg(setter, "GetCommunicationModeSettingsKey", "runtime");

            Assert.Contains(selector.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "ZenohPayloadDiagnostic" && p.Modifiers.Any(SyntaxKind.PublicKeyword));
            var descCtor = GetConstructor(selector, "Ros2ForUnityRuntimeDescriptor");
            AssertAssignment(descCtor, "ZenohPayloadDiagnostic", "zenohPayloadDiagnostic ?? string.Empty");
            AssertInvokedMethod(descCtor, "BuildAvailableCommunicationModes");

            var diagMethod = GetMethod(selector, "ComputeZenohPayloadDiagnostic");
            AssertHasStringLiteralContaining(diagMethod, "rmw_zenoh_cpp native library");
            AssertHasStringLiteralContaining(diagMethod, "StreamingAssets Zenoh router config");
            AssertHasStringLiteralContaining(diagMethod, "Rebuild or re-import the runtime ZIP");

            var descFactory = GetMethod(selector, "TryCreateDescriptor");
            Assert.Contains(descFactory.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(), oc => oc.Type.ToString() == "Ros2ForUnityRuntimeDescriptor");
            Assert.Contains(descFactory.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression is ConditionalExpressionSyntax cond
                     && cond.Condition.ToString() == "descriptor.CommunicationModes.Count == 0"
                     && cond.WhenTrue.IsKind(SyntaxKind.NullLiteralExpression)
                     && cond.WhenFalse.ToString() == "descriptor");

            AssertInvokedMethod(selector, "GetZenohPayloadDiagnostic");
            AssertIdentifierToken(capabilities, "ZenohRmwImplementation");
            AssertNoIdentifierToken(selector, "IsZenohCapableDistro");
            AssertMemberAccess(inspector, "status.SelectedRuntime.ZenohPayloadDiagnostic");
            AssertMemberAccess(inspector, "MessageType.Warning");

            var lyricalCtor = GetConstructor(lyricalRt, "ROS2ForUnity");
            var checkIntegrity = GetMethod(lyricalRt, "CheckIntegrity");
            Assert.True(checkIntegrity.Modifiers.Any(SyntaxKind.PublicKeyword));
            AssertInvokedMethod(checkIntegrity, "GetROSVersionSourced");
            Assert.NotNull(GetMethod(lyricalRt, "FailIntegrity"));
            AssertCallBeforeCall(lyricalCtor, "CheckIntegrity", "SetStandaloneRosDistro");
            AssertInvokedMethodWithSingleArg(lyricalCtor, "CheckROSSupport", "currentRos2Version");
            AssertInvokedMethodWithSingleArg(lyricalCtor, "SetStandaloneRosDistro", "currentRos2Version");
            AssertInvokedMethod(lyricalCtor, "SetStandaloneRmwImplementation");
            AssertHasStringLiteralContaining(lyricalCtor, "ROS2 version: ");
            AssertNoIdentifierToken(lyricalRt, "StackTrace");

            var winBlock = Assert.Single(lyricalCtor.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "GetOS() == Platform.Windows" && s.Else != null);
            Assert.NotNull(GetMethod(lyricalRt, "SetProcessEnvironmentVariable"));
            Assert.NotNull(GetMethod(lyricalRt, "_wputenv_s"));
            foreach (var forbidden in new[] { "SetStandaloneRosDistro", "SetStandalonePrefixPath", "SetStandaloneRmwImplementation", "SetStandaloneRcutilsConsoleMode" })
                Assert.DoesNotContain(winBlock.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => IsInvokedMethodName(i.Expression, forbidden));

            var completeShutdown = GetMethod(lyricalRt, "CompleteShutdownShared");
            AssertCallBeforeCall(completeShutdown, "StopAllExecutorsForRosShutdown", "CompleteNativeShutdownLocked");
            Assert.NotNull(GetMethod(lyricalRt, "TryReleaseNativeContextLocked"));

            AssertFieldModifiers(lyricalComp, "runtimeShutdownRequested", SyntaxKind.PrivateKeyword, SyntaxKind.VolatileKeyword);
            Assert.NotNull(GetMethod(lyricalComp, "StopAllExecutorsForRosShutdown"));
            Assert.NotNull(GetMethod(lyricalComp, "StopForRosShutdown"));
            Assert.NotNull(GetMethod(lyricalComp, "DisposeNodes"));
            Assert.Contains(lyricalComp.DescendantNodes().OfType<ThrowStatementSyntax>(),
                t => t.Expression is ObjectCreationExpressionSyntax oc && oc.Type.ToString() == "ObjectDisposedException");
            Assert.Contains(lyricalComp.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "ros2forUnity" && a.Right.IsKind(SyntaxKind.NullLiteralExpression));
            AssertInvokedMethod(GetMethod(lyricalComp, "Awake"), "PrewarmUnityMainThreadPaths");
            AssertAssignment(lyricalComp, "runtimeShutdownRequested", "false");

            AssertInvokedMethod(GetMethod(guard, "OnPlayModeStateChanged"), "OnExitingEditMode");
            var onExitEdit = GetMethod(guard, "OnExitingEditMode");
            AssertInvokedMethod(onExitEdit, "TryGetMissingZenohRouterDiagnostic");
            AssertAssignment(onExitEdit, "EditorApplication.isPlaying", "false");
            var requireRouter = GetMethod(guard, "TryGetMissingZenohRouterDiagnostic");
            AssertInvokedMethod(requireRouter, "HasR2fuNativeDemand");
            AssertInvokedMethod(requireRouter, "GetRmwImplementationForCommunicationMode");
            AssertMemberAccess(requireRouter, "status.SelectedRuntime");
            AssertIdentifierToken(requireRouter, "communicationMode");
            AssertMemberAccess(requireRouter, "Ros2ForUnityRuntimeSelection.ZenohRmwImplementation");
            AssertInvokedMethod(requireRouter, "IsZenohRouterProcessRunning");

            var nativeDemand = GetMethod(guard, "HasR2fuNativeDemand");
            AssertInvokedMethod(nativeDemand, "CaptureLoadedScenes");
            AssertInvokedMethodWithArg(nativeDemand, "HasExplicitPublishTransport", "R2fuProviderId");
            AssertInvokedMethodWithArg(nativeDemand, "HasExplicitSubscribeTransport", "R2fuProviderId");
            AssertInvokedMethod(nativeDemand, "FindProperty");
            AssertIdentifierToken(nativeDemand, "PublishTransportIdsSerializedProperty");
            AssertIdentifierToken(nativeDemand, "SubscribeTransportIdSerializedProperty");
            AssertInvokedMethod(nativeDemand, "SerializedArrayContains");
            Assert.Contains(nativeDemand.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Resources.FindObjectsOfTypeAll<MonoBehaviour>");
            AssertInvokedMethod(GetMethod(guard, "IsZenohRouterProcessRunning"), "GetProcesses", receiver: "Process");
            AssertHasStringLiteralContaining(guard, "rmw_zenohd");
            AssertHasStringLiteralContaining(guard, "_foxRunPublishTransportIds");
            AssertIdentifierToken(guard, "FoxRunInboundEnabledSerializedProperty");
            AssertHasStringLiteralContaining(guard, "_foxRunSubscribeTransportId");

            AssertInvokedMethod(lyricalVal, "FindRepoRoot", receiver: "Phase16Validation");
            Assert.DoesNotContain(lyricalVal.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "Combine")
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == "AppContext.BaseDirectory")
                     && i.ArgumentList.Arguments.Count(a => a.Expression is LiteralExpressionSyntax l && l.Token.ValueText == "..") >= 4);

            AssertCsprojCompiles(CsprojPath, "Phase163_32Validation.cs");
        }

        [Fact]
        public void Phase163_31JazzyRuntimeRefreshContracts()
        {
            var selector = ParseCSharp(SelectorPath, EditorSymbols);
            var capabilities = ParseCSharp(CapabilityPath, EditorSymbols);
            var jazzyRt = ParseCSharp(JazzyRuntimePath, EditorSymbols);
            var jazzyRtStandalone = ParseCSharp(JazzyRuntimePath, StandaloneSymbols);
            var jazzyComp = ParseCSharp(JazzyComponentPath, EditorSymbols);
            var jazzyCore = ParseCSharp(JazzyCorePath, EditorSymbols);

            AssertMemberAccess(selector, "Ros2ForUnityRuntimeCapabilityParser.Parse");
            AssertMemberAccess(selector, "capabilities.SupportsZenoh");
            AssertNoIdentifierToken(selector, "IsZenohCapableDistro");
            Assert.DoesNotContain(capabilities.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "lyrical");

            var isEmbedded = GetMethod(selector, "IsEmbeddedPackage");
            var comparisonDecl = Assert.Single(isEmbedded.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "comparison");
            var comparisonTernary = Assert.IsType<ConditionalExpressionSyntax>(comparisonDecl.Initializer?.Value);
            Assert.True(comparisonTernary.Condition is BinaryExpressionSyntax cmpCond
                        && cmpCond.IsKind(SyntaxKind.EqualsExpression)
                        && cmpCond.Left.ToString() == "Application.platform"
                        && cmpCond.Right.ToString() == "RuntimePlatform.WindowsEditor");
            Assert.Equal("StringComparison.OrdinalIgnoreCase", comparisonTernary.WhenTrue.ToString());
            Assert.Equal("StringComparison.Ordinal", comparisonTernary.WhenFalse.ToString());
            Assert.Contains(isEmbedded.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "StartsWith")
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[1].Expression.ToString() == "comparison");

            var jazzyCtor = GetConstructor(jazzyRtStandalone, "ROS2ForUnity");
            var checkIntegrity = GetMethod(jazzyRt, "CheckIntegrity");
            Assert.True(checkIntegrity.Modifiers.Any(SyntaxKind.PublicKeyword));
            AssertInvokedMethod(checkIntegrity, "GetROSVersionSourced");
            AssertInvokedMethod(checkIntegrity, "GetMetadataValue");
            Assert.NotNull(GetMethod(jazzyRt, "FailIntegrity"));
            AssertCallBeforeCall(jazzyCtor, "CheckROSSupport", "CheckIntegrity");
            AssertCallBeforeCall(jazzyCtor, "CheckIntegrity", "SetStandaloneRosDistro");
            AssertInvokedMethodWithSingleArg(jazzyCtor, "CheckROSSupport", "currentRos2Version");
            AssertInvokedMethodWithSingleArg(jazzyCtor, "SetStandaloneRosDistro", "currentRos2Version");
            AssertCallBeforeCall(jazzyCtor, "SetStandalonePrefixPath", "SetStandaloneRmwImplementation");
            Assert.DoesNotContain(jazzyRt.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                     && l.Token.ValueText.Contains("ROS2 version in standalone process environment does not match this runtime package", StringComparison.Ordinal));
            AssertHasStringLiteralContaining(jazzyCtor, "ROS2 version: ");
            AssertNoIdentifierToken(jazzyRt, "StackTrace");

            var checkSupport = GetMethod(jazzyRtStandalone, "CheckROSSupport");
            AssertInvokedMethodWithArg(checkSupport, "Quit", "ROS_NOT_SOURCED_ERROR_CODE");
            AssertInvokedMethodWithArg(checkSupport, "Quit", "ROS_BAD_VERSION_CODE");
            Assert.Contains(checkSupport.DescendantNodes().OfType<ThrowStatementSyntax>(),
                t => t.Expression is ObjectCreationExpressionSyntax oc && oc.Type.ToString() == "System.InvalidOperationException");
            Assert.Contains(checkSupport.DescendantNodes().OfType<ThrowStatementSyntax>(),
                t => t.Expression is ObjectCreationExpressionSyntax oc && oc.Type.ToString() == "System.NotSupportedException");

            var setRmw = GetMethod(jazzyRtStandalone, "SetStandaloneRmwImplementation");
            var rmwGuard = Assert.Single(setRmw.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Else == null
                     && s.Condition is InvocationExpressionSyntax i
                     && IsInvokedMethodName(i.Expression, "IsNullOrEmpty")
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].Expression is InvocationExpressionSyntax envCall
                     && envCall.Expression.ToString() == "Environment.GetEnvironmentVariable"
                     && envCall.ArgumentList.Arguments.Count == 1
                     && envCall.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax envLit
                     && envLit.IsKind(SyntaxKind.StringLiteralExpression)
                     && envLit.Token.ValueText == "RMW_IMPLEMENTATION");
            Assert.Contains(rmwGuard.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "SetProcessEnvironmentVariable"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax keyLit
                     && keyLit.IsKind(SyntaxKind.StringLiteralExpression)
                     && keyLit.Token.ValueText == "RMW_IMPLEMENTATION"
                     && i.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax valLit
                     && valLit.IsKind(SyntaxKind.StringLiteralExpression)
                     && valLit.Token.ValueText == "rmw_fastrtps_cpp");
            Assert.NotNull(GetMethod(jazzyRt, "PrewarmUnityMainThreadPaths"));
            AssertInvokedMethod(GetMethod(jazzyComp, "Awake"), "PrewarmUnityMainThreadPaths");
            AssertInvokedMethod(jazzyCore, "PrewarmUnityMainThreadPaths");

            var completeShutdown = GetMethod(jazzyRt, "CompleteShutdownShared");
            AssertCallBeforeCall(completeShutdown, "StopAllExecutorsForRosShutdown", "CompleteNativeShutdownLocked");
            Assert.Contains(jazzyRt.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Ros2cs.TryShutdown");

            Assert.Contains(jazzyComp.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "instances")
                     && f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Modifiers.Any(SyntaxKind.StaticKeyword)
                     && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword));
            Assert.NotNull(GetMethod(jazzyComp, "StopForRosShutdown"));
            Assert.NotNull(GetMethod(jazzyComp, "DisposeNodes"));
            AssertInvokedMethodWithArg(jazzyComp, "Remove", "this");

            var lazyConstruct = GetMethod(jazzyComp, "LazyConstruct");
            AssertIdentifierToken(lazyConstruct, "runtimeShutdownRequested");
            Assert.Contains(lazyConstruct.DescendantNodes().OfType<ThrowStatementSyntax>(),
                t => t.Expression is ObjectCreationExpressionSyntax oc && oc.Type.ToString() == "ObjectDisposedException");
            var startExecutor = GetMethod(jazzyComp, "StartExecutor");
            AssertIdentifierToken(startExecutor, "runtimeShutdownRequested");
            Assert.Contains(startExecutor.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.EqualsExpression) && b.Left.ToString() == "ros2forUnity" && b.Right.IsKind(SyntaxKind.NullLiteralExpression));
            AssertAssignment(GetMethod(jazzyComp, "MarkRuntimeShutdown"), "ros2forUnity", "null");

            AssertCsprojCompiles(CsprojPath, "Phase163_31Validation.cs");
            AssertPythonRegressionPinnedAndRegistered(BuilderCiTestPath, BuilderCiTestModule, BuilderCiTestSha256);
        }

        [Fact]
        public void Phase163_20BridgeAndR2fuBoundaryContracts()
        {
            var tcp = ParseCSharp("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Ros2BridgeTcpClient.cs");
            var shell = ParseCSharp("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Ros2BridgeRuntimeShell.cs");
            var selector = ParseCSharp(SelectorPath, EditorSymbols);
            var inspector = ParseCSharp(InspectorPath, EditorSymbols);
            var guard = ParseCSharp(GuardPath, EditorSymbols);
            var helper = ParseCSharp("Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseRos2ForUnityValidationHelpers.cs");
            var frame = ParseCSharp("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Ros2BridgeFrame.cs");

            var connectCall = tcp.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "task.Wait" && i.ArgumentList.Arguments.Any(a => a.ToString() == "timeoutMs"));
            var nullClientAssign = tcp.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.IsKind(SyntaxKind.SimpleAssignmentExpression) && a.Left.ToString() == "client" && a.Right.IsKind(SyntaxKind.NullLiteralExpression));
            Assert.True(connectCall.Span.End < nullClientAssign.SpanStart);
            Assert.Contains(tcp.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                c => c.Expression.ToString() == "client" && c.WhenNotNull.ToString() == ".Dispose()");
            AssertFieldExists(shell, "_sendTimeoutMs");
            AssertFieldExists(shell, "_joinTimeoutMs");

            var writeAtomic = GetMethod(selector, "WriteManifestAtomically");
            Assert.Contains(writeAtomic.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "File.Replace"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[0].ToString() == "tempPath"
                     && i.ArgumentList.Arguments[1].ToString() == "manifestPath"
                     && i.ArgumentList.Arguments[2].Expression.IsKind(SyntaxKind.NullLiteralExpression));
            Assert.Contains(selector.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "File.Replace"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[0].ToString() == "tempPath"
                     && i.ArgumentList.Arguments[1].ToString() == "manifestPath"
                     && i.ArgumentList.Arguments[2].Expression.IsKind(SyntaxKind.NullLiteralExpression));
            AssertInvokedMethod(selector, "BuildRuntimePackageReference");
            var buildRef = GetMethod(selector, "BuildRuntimePackageReference");
            Assert.Contains(buildRef.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "GetRelativePath")
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].Expression.ToString() == "projectPackagesDirectory"
                     && i.ArgumentList.Arguments[1].Expression.ToString() == "runtimePackageDirectory");
            Assert.DoesNotContain(selector.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                     && l.Token.ValueText.Contains("file:../../Packages/", StringComparison.Ordinal));
            Assert.Contains(selector.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "status.SelectedRuntime == null");
            AssertInvokedMethod(selector, "RestoreProcessEnvironment");
            AssertInvokedMethodWithArg(selector, "Set", "\"RMW_IMPLEMENTATION\"");

            Assert.NotNull(GetMethod(inspector, "DrawPendingResolveMessage"));
            var switchMethod = GetMethod(inspector, "SwitchAndResolve");
            var pendingAssign = switchMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.Left.ToString() == "_pendingResolveMessage");
            var switchCall = switchMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => IsInvokedMethodName(i.Expression, "SwitchActiveRuntimePackage"));
            Assert.True(pendingAssign.Span.End < switchCall.SpanStart);
            AssertNoInvokedMethod(switchMethod, "HelpBox", receiver: "EditorGUILayout");

            AssertHasStringLiteralContaining(guard, "assembly reload is continuing before Play Mode fully exited");
            AssertMemberAccess(guard, "EditorApplication.isPlayingOrWillChangePlaymode");
            AssertInvokedMethod(guard, "LockReloadAssemblies", receiver: "EditorApplication");
            AssertInvokedMethod(guard, "RequestNativeRuntimeShutdownBeforeReload");
            AssertIdentifierToken(guard, "FoxRunLoadedSceneContractProbe");
            AssertIdentifierToken(guard, "Ros2UnityComponentSuffix");
            Assert.DoesNotContain(guard.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "ROS2.ROS2UnityComponent");
            AssertHasStringLiteralContaining(guard, "ShutdownShared");

            var lockMethod = GetMethod(guard, "LockReloadAssembliesForNativePlayMode");
            AssertInvokedMethod(lockMethod, "Log", receiver: "Debug");
            AssertNoInvokedMethod(lockMethod, "LogWarning", receiver: "Debug");
            var persistedLockCall = lockMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "SessionState.GetBool"
                            && i.ArgumentList.Arguments.Any(a => a.ToString() == "ReloadAssembliesLockedForR2fuKey"));
            var lockCall = lockMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "EditorApplication.LockReloadAssemblies");
            Assert.True(persistedLockCall.Span.End < lockCall.SpanStart);
            AssertAssignment(lockMethod, "_reloadAssembliesLockedForR2fu", "true");

            var shutdownMethod = GetMethod(guard, "RequestNativeRuntimeShutdownBeforeReload");
            AssertInvokedMethod(shutdownMethod, "Log", receiver: "Debug");
            AssertNoInvokedMethod(shutdownMethod, "LogWarning", receiver: "Debug");
            AssertHasStringLiteralContaining(guard, "failed to unlock editor assembly reloads after Play Mode exit");
            AssertHasStringLiteralContaining(guard, "native shutdown hook failed");
            AssertInvokedMethod(guard, "LogWarning", receiver: "Debug");

            Assert.Contains(helper.DescendantNodes().OfType<CatchClauseSyntax>(),
                c => c.Declaration?.Type.ToString() == "FileNotFoundException");
            AssertHasStringLiteralContaining(helper, "git is not in PATH");

            var payloadMem = Assert.Single(frame.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Identifier.ValueText == "PayloadMemory");
            Assert.True(payloadMem.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.Equal("ReadOnlyMemory<byte>", payloadMem.Type.ToString());
            AssertHasStringLiteralContaining(frame, "Use PayloadMemory for a non-allocating read-only view");

            AssertCsprojCompiles(CsprojPath, "Phase163_20Validation.cs");
        }

        [Fact]
        public void Phase163_27RuntimeSelectionAndPlayModeContracts()
        {
            var selector = ParseCSharp(SelectorPath, EditorSymbols);
            var inspector = ParseCSharp(InspectorPath, EditorSymbols);
            var guard = ParseCSharp(GuardPath, EditorSymbols);
            var provider = ParseCSharp("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2TransportProvider.cs", EditorSymbols);
            var setupDrawer = ParseCSharp("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityManagerSetupDrawer.cs", EditorSymbols);
            var providerDrawer = ParseCSharp("Packages/dev.unity2foxglove.ros2forunity/Editor/Native/FoxRunR2fuProviderDrawer.cs", EditorSymbols);
            var managerPublish = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.PublishData.cs", EditorSymbols);

            var writeAtomic = GetMethod(selector, "WriteManifestAtomically");
            Assert.Contains(writeAtomic.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "File.Replace"
                     && i.ArgumentList.Arguments.Count == 3
                     && i.ArgumentList.Arguments[0].ToString() == "tempPath"
                     && i.ArgumentList.Arguments[1].ToString() == "manifestPath"
                     && i.ArgumentList.Arguments[2].Expression.IsKind(SyntaxKind.NullLiteralExpression));
            AssertInvokedMethod(selector, "DetectLineEnding");
            AssertInvokedMethod(selector, "SerializeManifest");
            var resolveLambda = selector.DescendantNodes().OfType<ArgumentSyntax>()
                .First(a => a.NameColon?.Name.Identifier.ValueText == "resolve" && a.ToString().Contains("Client.Resolve()", StringComparison.Ordinal));
            var invalidateCall = selector.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => IsInvokedMethodName(i.Expression, "InvalidateStatusCache") && i.SpanStart > resolveLambda.Span.End);
            var applyEnvCall = selector.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => IsInvokedMethodName(i.Expression, "ApplyCommunicationModeEnvironment") && i.SpanStart > invalidateCall.Span.End);
            Assert.True(resolveLambda.Span.End < invalidateCall.SpanStart && invalidateCall.Span.End < applyEnvCall.SpanStart);

            Assert.Contains(selector.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "EnumerateDirectories")
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == "SearchOption.AllDirectories"));
            AssertInvokedMethodWithArg(selector, "HasNativeLibrary", "\"rmw_zenoh_cpp\"");
            AssertHasStringLiteralContaining(selector, ".dll");
            AssertHasStringLiteralContaining(selector, ".so");
            AssertHasStringLiteralContaining(selector, ".dylib");

            var drawPopup = GetMethod(inspector, "DrawRuntimePopup");
            Assert.Contains(drawPopup.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                     && a.Left.ToString() == "popupLabels[0]"
                     && a.Right is LiteralExpressionSyntax literal
                     && literal.IsKind(SyntaxKind.StringLiteralExpression)
                     && literal.Token.ValueText == "No active runtime");
            var runtimeIndexDecl = Assert.Single(drawPopup.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "runtimeIndex");
            var runtimeIndexCond = Assert.IsType<ConditionalExpressionSyntax>(runtimeIndexDecl.Initializer?.Value);
            var runtimeIndexEq = Assert.IsType<BinaryExpressionSyntax>(runtimeIndexCond.Condition);
            Assert.True(runtimeIndexEq.IsKind(SyntaxKind.EqualsExpression));
            Assert.Equal("popupLabels.Length", runtimeIndexEq.Left.ToString());
            Assert.Equal("installed.Length", runtimeIndexEq.Right.ToString());
            Assert.Equal("changedIndex", runtimeIndexCond.WhenTrue.ToString());
            var adjustedIndex = Assert.IsType<BinaryExpressionSyntax>(runtimeIndexCond.WhenFalse);
            Assert.True(adjustedIndex.IsKind(SyntaxKind.SubtractExpression));
            Assert.Equal("changedIndex", adjustedIndex.Left.ToString());
            Assert.Equal("1", adjustedIndex.Right.ToString());
            var drawRestart = GetMethod(inspector, "DrawRestartStatus");
            AssertInvokedMethodWithArg(drawRestart, "GetRuntimePackageRequiringEditorRestart", "status");
            AssertInvokedMethodWithArg(drawRestart, "GetCommunicationModeRequiringEditorRestart", "status");
            AssertNoInvokedMethod(drawRestart, "GetStatus");

            Assert.Contains(guard.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                     && a.Left.ToString() == "CompilationPipeline.compilationFinished"
                     && a.Right.ToString() == "OnCompilationFinished");
            var beforeReload = GetMethod(guard, "OnBeforeAssemblyReload");
            var reloadEarlyExit = Assert.Single(beforeReload.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is BinaryExpressionSyntax be
                     && be.IsKind(SyntaxKind.LogicalAndExpression)
                     && be.Left is PrefixUnaryExpressionSyntax leftNot
                     && leftNot.IsKind(SyntaxKind.LogicalNotExpression)
                     && leftNot.Operand.ToString() == "compilationStartedWhilePlaying"
                     && be.Right is PrefixUnaryExpressionSyntax rightNot
                     && rightNot.IsKind(SyntaxKind.LogicalNotExpression)
                     && rightNot.Operand.ToString() == "EditorApplication.isPlaying");
            var reloadEarlyExitBlock = Assert.IsType<BlockSyntax>(reloadEarlyExit.Statement);
            Assert.IsType<ReturnStatementSyntax>(reloadEarlyExitBlock.Statements.Last());
            var clearCompilationFlag = Assert.Single(beforeReload.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "SessionState.SetBool"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].ToString() == "CompilationStartedWhileR2fuPlayModeKey"
                     && i.ArgumentList.Arguments[1].Expression.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.True(reloadEarlyExit.Span.End < clearCompilationFlag.SpanStart);
            AssertReloadReasonConditional(beforeReload, reloadEarlyExit.Span.End, "RequestNativeRuntimeShutdownBeforeReload");
            AssertReloadReasonConditional(beforeReload, reloadEarlyExit.Span.End, "StopPlayModeBeforeNativeReload");
            Assert.NotNull(GetMethod(guard, "ScheduleReloadAssembliesUnlock"));
            AssertInvokedMethod(guard, "UnlockReloadAssemblies", receiver: "EditorApplication");
            AssertMemberAccess(guard, "PlayModeStateChange.ExitingPlayMode");
            AssertMemberAccess(guard, "PlayModeStateChange.EnteredEditMode");

            var sessionClass = Assert.Single(provider.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == "Session"
                     && c.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && c.Modifiers.Any(SyntaxKind.SealedKeyword)
                     && c.BaseList?.Types.Any(t => t.Type.ToString() == "IFoxRunTransportSession") == true);
            var disposeMethod = GetMethod(sessionClass, "Dispose");
            Assert.Contains(disposeMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Volatile.Read"
                     && i.ArgumentList.Arguments.Single().RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                     && i.ArgumentList.Arguments.Single().Expression.ToString() == "_owner");
            Assert.Contains(disposeMethod.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "owner != null && owner.Release(Generation)"
                     && s.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Any(
                         i => i.Expression.ToString() == "Interlocked.CompareExchange"
                              && i.ArgumentList.Arguments.Count == 3
                              && i.ArgumentList.Arguments[0].RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                              && i.ArgumentList.Arguments[0].Expression.ToString() == "_owner"
                              && i.ArgumentList.Arguments[1].Expression.IsKind(SyntaxKind.NullLiteralExpression)
                              && i.ArgumentList.Arguments[2].ToString() == "owner"));
            Assert.Contains(provider.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "manager.UnregisterFoxRunTransportProvider"
                     && i.ArgumentList.Arguments.Single().ToString() == "this");

            AssertIdentifierToken(setupDrawer, "IFoxRunManagerSetupDrawer");
            Assert.Equal(1, setupDrawer.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "FoxRunManagerSetupDrawerRegistry.Register"));
            Assert.Equal(1, GetMethod(setupDrawer, "Draw").DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => IsInvokedMethodName(i.Expression, "DrawActiveRuntimeSelector")));
            Assert.Equal(1, setupDrawer.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => IsInvokedMethodName(i.Expression, "DrawActiveRuntimeSelector")));
            Assert.DoesNotContain(providerDrawer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "DrawActiveRuntimeSelector"));
            var drawExt = GetMethod(managerPublish, "DrawFoxRunTransportProviderExtensions");
            Assert.Equal(1, drawExt.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "FoxRunManagerSetupDrawerRegistry.Capture"));
            Assert.Equal(1, drawExt.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "setupDrawer.Draw"));
            Assert.DoesNotContain(setupDrawer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Type.GetType");

            var asmdefPath = Path.Combine(TestSources.RepoRoot, "Packages/dev.unity2foxglove.ros2forunity/Editor/Unity2Foxglove.Ros2ForUnity.Editor.asmdef".Replace('/', Path.DirectorySeparatorChar));
            var asmdef = JObject.Parse(File.ReadAllText(asmdefPath));
            Assert.Equal("Unity2Foxglove.Ros2ForUnity.Editor", (string)asmdef["name"]);
            Assert.Contains(asmdef["references"] ?? new JArray(), t => (string)t == "Unity.FoxgloveSDK.Editor");
            Assert.Empty(asmdef["defineConstraints"] ?? new JArray());

            AssertCsprojCompiles(CsprojPath, "Phase163_27Validation.cs");
        }

        private static CompilationUnitSyntax ParseCSharp(string relativePath, params string[] symbols)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected C# file: " + relativePath);
            var options = new CSharpParseOptions(preprocessorSymbols: symbols);
            var mainRoot = CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
            var decomposedDir = Path.Combine(
                Path.GetDirectoryName(fullPath) ?? string.Empty,
                "Decomposed",
                Path.GetFileNameWithoutExtension(fullPath));
            if (!Directory.Exists(decomposedDir))
                return mainRoot;

            var parts = Directory.GetFiles(decomposedDir, "*.cs").OrderBy(p => p, StringComparer.Ordinal)
                .Select(p => CSharpSyntaxTree.ParseText(File.ReadAllText(p), options).GetCompilationUnitRoot())
                .ToArray();
            var usings = mainRoot.Usings.AddRange(parts.SelectMany(p => p.Usings));
            var members = mainRoot.Members.AddRange(parts.SelectMany(p => p.Members));
            return SyntaxFactory.CompilationUnit(mainRoot.Externs, usings, mainRoot.AttributeLists, members);
        }

        private static void AssertPythonRegressionPinnedAndRegistered(string relativePath, string moduleName, string expectedLfSha256)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing pinned Python regression test: " + relativePath);
            var raw = File.ReadAllBytes(fullPath);
            var normalized = new List<byte>(raw.Length);
            for (var i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '\r' && i + 1 < raw.Length && raw[i + 1] == '\n')
                    continue;
                normalized.Add(raw[i]);
            }
            using var sha = SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(normalized.ToArray())).Replace("-", string.Empty).ToLowerInvariant();
            Assert.Equal(expectedLfSha256, actual);

            var invPath = Path.Combine(TestSources.RepoRoot, "Scripts", "release", "regression_inventory.py");
            var inPortableLane = false;
            var registered = false;
            var expectedEntry = "\"" + moduleName + "\",";
            foreach (var rawLine in File.ReadAllLines(invPath))
            {
                var trimmed = rawLine.Trim();
                if (trimmed == "\"portable-regression-tooling\": (") { inPortableLane = true; continue; }
                if (!inPortableLane) continue;
                if (trimmed == "),") break;
                if (trimmed == expectedEntry) registered = true;
            }
            Assert.True(registered, $"Module {moduleName} must remain registered in portable-regression-tooling lane.");
        }

        private static void AssertCsprojCompiles(string relativePath, string include)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var doc = XDocument.Load(fullPath);
            Assert.Contains(doc.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => e.Attribute("Include")?.Value == include);
        }

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
            => Assert.Single(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);

        private static ConstructorDeclarationSyntax GetConstructor(SyntaxNode root, string typeName)
            => Assert.Single(root.DescendantNodes().OfType<ConstructorDeclarationSyntax>(), c => c.Identifier.ValueText == typeName);

        private static void AssertFieldExists(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));

        private static void AssertFieldModifiers(SyntaxNode root, string name, params SyntaxKind[] requiredModifiers)
        {
            var field = Assert.Single(root.DescendantNodes().OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));
            foreach (var mod in requiredModifiers)
                Assert.True(field.Modifiers.Any(mod), $"Field {name} missing modifier {mod}");
        }

        private static void AssertAssignment(SyntaxNode root, string left, string right)
            => Assert.Contains(root.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression) && a.Left.ToString() == left && a.Right.ToString() == right);

        private static void AssertCallBeforeCall(SyntaxNode root, string firstMethod, string secondMethod)
        {
            var first = root.DescendantNodes().OfType<InvocationExpressionSyntax>().First(i => IsInvokedMethodName(i.Expression, firstMethod));
            var second = root.DescendantNodes().OfType<InvocationExpressionSyntax>().First(i => IsInvokedMethodName(i.Expression, secondMethod));
            Assert.True(first.Span.End < second.SpanStart, $"{firstMethod} must precede {secondMethod}");
        }

        private static void AssertInvokedMethod(SyntaxNode root, string methodName, string receiver = null)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && (receiver == null || (i.Expression is MemberAccessExpressionSyntax ma && ma.Expression.ToString() == receiver)));

        private static void AssertInvokedMethodWithArg(SyntaxNode root, string methodName, string argText)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && i.ArgumentList.Arguments.Any(a => a.ToString() == argText));

        private static void AssertInvokedMethodWithSingleArg(SyntaxNode root, string methodName, string argText)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].Expression.ToString() == argText);

        private static void AssertNoInvokedMethod(SyntaxNode root, string methodName, string receiver = null)
            => Assert.DoesNotContain(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && (receiver == null || (i.Expression is MemberAccessExpressionSyntax ma && ma.Expression.ToString() == receiver)));

        private static void AssertMemberAccess(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == expected);

        private static void AssertIdentifierToken(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

        private static void AssertNoIdentifierToken(SyntaxNode root, string name)
            => Assert.DoesNotContain(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

        private static void AssertHasStringLiteralContaining(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains(expected, StringComparison.Ordinal));

        private static void AssertReloadReasonConditional(SyntaxNode method, int afterPosition, string methodName)
        {
            Assert.Contains(method.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.SpanStart > afterPosition
                     && IsInvokedMethodName(i.Expression, methodName)
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].Expression is ConditionalExpressionSyntax cond
                     && cond.Condition.ToString() == "compilationStartedWhilePlaying"
                     && cond.WhenTrue is LiteralExpressionSyntax wt
                     && wt.IsKind(SyntaxKind.StringLiteralExpression)
                     && wt.Token.ValueText == "script compilation assembly reload"
                     && cond.WhenFalse is LiteralExpressionSyntax wf
                     && wf.IsKind(SyntaxKind.StringLiteralExpression)
                     && wf.Token.ValueText == "assembly reload");
        }

        private static bool IsInvokedMethodName(ExpressionSyntax expr, string expected) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText == expected,
            GenericNameSyntax gen => gen.Identifier.ValueText == expected,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText == expected,
            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText == expected,
            _ => false
        };
    }
}
