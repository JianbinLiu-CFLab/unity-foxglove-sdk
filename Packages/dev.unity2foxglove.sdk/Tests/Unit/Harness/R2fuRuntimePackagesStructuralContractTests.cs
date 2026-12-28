// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, JSON, YAML, and script-pin structural contracts for Humble, Jazzy, and Lyrical R2FU runtime packages.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class R2fuRuntimePackagesStructuralContractTests
    {
        private const string ScriptTestPath = "Scripts/smoke/ros2/regression_checks/test_r2fu_runtime_script_contracts.py";
        private const string ScriptTestModule = "Scripts.smoke.ros2.regression_checks.test_r2fu_runtime_script_contracts";
        private const string ScriptTestSha256 = "0b82bc9fe9ad48cf15254001284b643ef266e678e17db39dfd2188930380edb4";

        private const string JazzyExpectedSha = "25040a5326aa756d31093771ffb3e461e17a4dc0e117a14567ac488bbfb8275d";
        private const string AdapterPackage = "Packages/dev.unity2foxglove.ros2forunity";
        private const string HumblePackage = "Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64";
        private const string JazzyPackage = "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64";
        private const string LyricalPackage = "Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64";

        private static readonly string[] R2fuEditorSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_EDITOR",
            "UNITY_EDITOR_WIN",
            "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
        };

        [Fact]
        public void LyricalRuntimePackageAndZenohContracts()
        {
            VerifyScriptContractPin();

            using (var doc = ReadJson(LyricalPackage + "/RuntimeSupport/runtime-manifest.json"))
            {
                var root = doc.RootElement;
                Assert.Equal("r2fu-lyrical-win64", root.GetProperty("runtimeId").GetString());
                Assert.Equal("lyrical", root.GetProperty("rosDistro").GetString());
                Assert.Equal("Supported", root.GetProperty("supportLevel").GetString());
                var rmws = root.GetProperty("supportedRmwImplementations").EnumerateArray().Select(e => e.GetString()).ToList();
                Assert.Contains("rmw_zenoh_cpp", rmws);
            }
            using (var doc = ReadJson(LyricalPackage + "/RuntimeSupport/r2fu-lyrical-win64-runtime-inventory.json"))
            {
                var rmws = doc.RootElement.GetProperty("supportedRmwImplementations").EnumerateArray().Select(e => e.GetString()).ToList();
                Assert.Contains("rmw_zenoh_cpp", rmws);
            }

            var lyricalRuntime = ParseTree(LyricalPackage + "/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs", R2fuEditorSymbols);
            var lyricalLifecycle = ParseTree(LyricalPackage + "/Runtime/Ros2ForUnity/Scripts/Decomposed/ROS2ForUnity/ROS2ForUnity.Lifecycle.cs", R2fuEditorSymbols);
            RequireLiteralPresent(CollectStrings(lyricalRuntime), "dev.unity2foxglove.ros2forunity.runtime.lyrical.win64");
            VerifyRuntimeAsmdef(LyricalPackage + "/Runtime/Ros2ForUnity/Scripts/Unity2Foxglove.Ros2ForUnity.Runtime.LyricalWin64.asmdef");
            VerifyNativeAsmdef(AdapterPackage + "/Runtime/Native/Unity2Foxglove.Ros2ForUnity.Native.asmdef");

            var selector = ParseTree(AdapterPackage + "/Editor/Ros2ForUnityRuntimeSelection.cs", R2fuEditorSymbols);
            var selectorDiscovery = ParseTree(AdapterPackage + "/Editor/Decomposed/Ros2ForUnityRuntimeSelection/Discovery.cs", R2fuEditorSymbols);
            var selectorManifest = ParseTree(AdapterPackage + "/Editor/Decomposed/Ros2ForUnityRuntimeSelection/Manifest.cs", R2fuEditorSymbols);
            var selectorSession = ParseTree(AdapterPackage + "/Editor/Decomposed/Ros2ForUnityRuntimeSelection/SessionAndCommunication.cs", R2fuEditorSymbols);
            var selectorRestart = ParseTree(AdapterPackage + "/Editor/Decomposed/Ros2ForUnityRuntimeSelection/RestartAndEnvironment.cs", R2fuEditorSymbols);
            var selectorIds = CollectIdentifiers(selector);
            var discoveryIds = CollectIdentifiers(selectorDiscovery);
            var manifestIds = CollectIdentifiers(selectorManifest);
            foreach (var token in new[]
            {
                "RuntimePackagePrefix",
                "SupportsZenoh",
                "FastDdsCommunicationMode",
                "ZenohCommunicationMode",
            })
            {
                Assert.Contains(token, selectorIds);
            }
            Assert.Contains("DiscoverCandidateRuntimes", discoveryIds);
            Assert.Contains("GetZenohPayloadDiagnostic", discoveryIds);
            Assert.Contains("HasNativeLibrary", manifestIds);
            var restartIds = CollectIdentifiers(selectorRestart);
            var sessionIds = CollectIdentifiers(selectorSession);
            Assert.Contains("EditorUserSettings", sessionIds);
            Assert.Contains("GetCommunicationModeForRuntime", sessionIds);
            Assert.Contains("SessionState", sessionIds);
            Assert.Contains("GetRuntimePackageRequiringEditorRestart", restartIds);
            Assert.Contains("RestartEditorInCleanProcess", restartIds);
            Assert.Contains("BuildCleanRestartPath", restartIds);
            Assert.Contains("ProcessStartInfo", restartIds);
            Assert.Contains(selectorRestart.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "UseShellExecute" && a.Right.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(selectorRestart.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "EditorApplication.Exit"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "0");
            RequireLiteralPresent(CollectStrings(selectorManifest), "DEFAULT_RMW_ZENOH_SESSION_CONFIG.json5");
            Assert.Contains(selectorManifest.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "HasNativeLibrary"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "pluginRoot"
                    && IsStringLiteral(inv.ArgumentList.Arguments[1].Expression, "rmw_zenoh_cpp"));

            Assert.Contains("GetRmwImplementationForCommunicationMode", sessionIds);
            Assert.Contains("BindActiveRuntimeForPlayMode", sessionIds);
            Assert.Contains("EnvironmentVariables", restartIds);
            RequireLiteralPresent(CollectStrings(selectorRestart), "RMW_IMPLEMENTATION");
            Assert.Contains(selectorRestart.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Ros2ForUnityEditorEnvironmentLease.Set");

            var guard = ParseTree(AdapterPackage + "/Editor/Ros2ForUnityRuntimePlayModeGuard.cs", R2fuEditorSymbols);
            var guardIds = CollectIdentifiers(guard);
            foreach (var token in new[]
            {
                "BindActiveRuntimeForPlayMode",
                "GetCommunicationModeRequiringEditorRestart",
                "CompilationStartedWhileR2fuPlayModeKey",
            })
            {
                Assert.Contains(token, guardIds);
            }
            AssertMemberAccess(guard, "PlayModeStateChange", "ExitingEditMode");
            AssertMemberAccess(guard, "CompilationPipeline", "compilationStarted");
            AssertMemberAccess(guard, "AssemblyReloadEvents", "beforeAssemblyReload");
            RequireLiteralPresent(CollectStrings(guard), "native ROS2/RMW DLLs cannot be safely unloaded during Play Mode");

            var inspector = ParseTree(AdapterPackage + "/Editor/Ros2ForUnityRuntimeSelectorInspector.cs", R2fuEditorSymbols);
            var drawModePopup = RequireMethod(inspector, "DrawCommunicationModePopup");
            Assert.Contains(drawModePopup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Ros2ForUnityRuntimeSelection.GetCommunicationModeIds"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "selectedRuntime");
            Assert.Contains(drawModePopup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Ros2ForUnityRuntimeSelection.GetCommunicationModeLabels"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "selectedRuntime");
            var inspectorIds = CollectIdentifiers(inspector);
            Assert.Contains("GetCommunicationModeRequiringEditorRestart", inspectorIds);
            AssertMemberAccess(inspector, "EditorApplication", "isPlayingOrWillChangePlaymode");
            var inspectorStrings = CollectStrings(inspector);
            RequireLiteralPresent(inspectorStrings, "Communication Mode");
            RequireLiteralPresent(inspectorStrings, "RMW DLLs");
            Assert.Contains(inspector.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.GreaterThanExpression)
                    && b.Left.ToString() == "status.SelectedRuntime.CommunicationModes.Count"
                    && b.Right.ToString() == "1");

            var capabilities = ParseTree(AdapterPackage + "/Editor/Ros2ForUnityRuntimeCapabilityModel.cs", R2fuEditorSymbols);
            var capStrings = CollectStrings(capabilities);
            RequireLiteralPresent(capStrings, "FastDDS (default)");
            RequireLiteralPresent(capStrings, "Zenoh (rmw_zenoh_cpp)");

            VerifyUnityManifestLocalReference();
            AssertProjectCompiles("R2fuLyricalRuntimePackageValidation.cs");

            // Constructor ordering and lifecycle checks from Zenoh router shutdown contract.
            var ctor = lyricalLifecycle.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .FirstOrDefault(c => c.ParameterList.Parameters.Count == 0);
            Assert.NotNull(ctor);
            var windowsIf = ctor.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(s => s.Condition.ToString() == "GetOS() == Platform.Windows");
            Assert.NotNull(windowsIf);
            Assert.Contains(windowsIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "SetEnvPathVariable");
            foreach (var callName in new[]
            {
                "SetStandaloneRosDistro",
                "SetStandalonePrefixPath",
                "SetStandaloneRmwImplementation",
                "SetStandaloneRcutilsConsoleMode",
            })
            {
                var beforeCall = ctor.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .FirstOrDefault(inv => inv.Expression.ToString() == callName);
                Assert.NotNull(beforeCall);
                Assert.True(beforeCall.SpanStart < windowsIf.SpanStart, callName + " must run before Windows block");
            }
            Assert.Contains(lyricalLifecycle.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression)
                    && b.Left.ToString() == "lifecycleState"
                    && b.Right.ToString() == "LifecycleState.Initialized");
            Assert.Contains(lyricalLifecycle.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null && r.Expression.IsKind(SyntaxKind.FalseLiteralExpression));

            var lyricalComp = ParseTree(LyricalPackage + "/Runtime/Ros2ForUnity/Scripts/ROS2UnityComponent.cs", R2fuEditorSymbols);
            var compIds = CollectIdentifiers(lyricalComp);
            foreach (var token in new[]
            {
                "instances",
                "StopAllExecutorsForRosShutdown",
                "MarkRuntimeShutdownPendingExecutor",
                "runtimeShutdownRequested",
                "ObjectDisposedException",
                "DisallowMultipleComponent",
            })
            {
                Assert.Contains(token, compIds);
            }
            Assert.Contains(lyricalComp.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "instances.Add"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.ThisExpression));
            Assert.Contains(lyricalComp.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "instances.Remove"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.ThisExpression));
            var awake = RequireMethod(lyricalComp, "Awake");
            Assert.Contains(awake.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ROS2ForUnity.PrewarmUnityMainThreadPaths");
            var okMethod = RequireMethod(lyricalComp, "Ok");
            var needsAssign = okMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .FirstOrDefault(a => a.Left.ToString() == "needsConstruct" && a.Right.ToString() == "ros2forUnity == null");
            var needsIf = okMethod.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(s => s.Condition.ToString() == "needsConstruct");
            var lastLock = okMethod.DescendantNodes().OfType<LockStatementSyntax>()
                .LastOrDefault(l => l.Expression.ToString() == "mutex");
            Assert.NotNull(needsAssign);
            Assert.NotNull(needsIf);
            Assert.NotNull(lastLock);
            Assert.True(needsIf.SpanStart < lastLock.SpanStart);
            var startMethod = RequireMethod(lyricalComp, "Start");
            Assert.Contains(startMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "LazyConstruct");
            var updateMethod = RequireMethod(lyricalComp, "Update");
            Assert.Contains(updateMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "StartExecutor");
            var startExec = RequireMethod(lyricalComp, "StartExecutor");
            Assert.Contains(startExec.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "executor.Start");
            AssertMemberAccess(startExec, "executor", "IsRunning");
            var stopExec = RequireMethod(lyricalComp, "StopExecutor");
            AssertMemberAccess(stopExec, "executor", "IsExecutorThread");
            Assert.Contains(stopExec.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "executor.Stop");
            RequireLiteralPresent(CollectStrings(stopExec), "did not stop within 2 seconds");

            var bridge = ParseTree(AdapterPackage + "/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.Publishing.cs", R2fuEditorSymbols);
            var bridgeIds = CollectIdentifiers(bridge);
            foreach (var token in new[]
            {
                "CreateSensorPublisher",
                "ZenohBackpressurePublishSlowThresholdMs",
                "ZenohBackpressureCooldownSeconds",
                "IsZenohRmwActive",
                "ShouldSkipZenohBackpressureFrame",
                "UpdateZenohBackpressure",
            })
            {
                Assert.Contains(token, bridgeIds);
            }
            var onPackedFrame = RequireMethod(bridge, "OnPackedPointCloudFrameReady");
            Assert.Contains(onPackedFrame.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "UpdateZenohBackpressure"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "publishMs");
            var bridgeStrings = CollectStrings(bridge);
            RequireLiteralPresent(bridgeStrings, "RMW_IMPLEMENTATION");
            RequireLiteralPresent(bridgeStrings, "zenohBackpressureSkip");

            var sceneLines = File.ReadAllLines(RepoPath("Unity2Foxglove/Assets/Scenes/Phase138_Foxglove_MCAP_Smoke.unity"));
            Assert.True(sceneLines.Any(l => l.IndexOf("_publishPackedPointCloudTfAnchor: 1", StringComparison.Ordinal) >= 0));
            Assert.True(sceneLines.Any(l => l.IndexOf("_packedPointCloudTfParentFrame: map", StringComparison.Ordinal) >= 0));
            Assert.True(sceneLines.Any(l => l.IndexOf("_frameId: os_lidar", StringComparison.Ordinal) >= 0));

            var localPlaySetup = ParseTree("Unity2Foxglove/Assets/Editor/Phase162LocalZenohPlaySetup.cs", R2fuEditorSymbols);
            Assert.Contains(localPlaySetup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "SetField"
                    && inv.ArgumentList.Arguments.Count >= 3
                    && IsStringLiteral(inv.ArgumentList.Arguments[1].Expression, "_publishPackedPointCloudTfAnchor")
                    && inv.ArgumentList.Arguments[2].Expression.IsKind(SyntaxKind.TrueLiteralExpression));
            Assert.Contains(localPlaySetup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "SetField"
                    && inv.ArgumentList.Arguments.Count >= 3
                    && IsStringLiteral(inv.ArgumentList.Arguments[1].Expression, "_frameId")
                    && IsStringLiteral(inv.ArgumentList.Arguments[2].Expression, "os_lidar"));
            Assert.Contains(localPlaySetup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "SessionState.GetBool"
                    && inv.ArgumentList.Arguments.Count >= 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "PlayRequestedKey");
            Assert.Contains(localPlaySetup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "SessionState.SetBool"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "PlayRequestedKey"
                    && inv.ArgumentList.Arguments[1].Expression.IsKind(SyntaxKind.TrueLiteralExpression));
            AssertMemberAccess(localPlaySetup, "EditorApplication", "isPlayingOrWillChangePlaymode");

            using (var adoptionDoc = ReadJson(AdapterPackage + "/Compliance/ros2-for-unity-adoption-manifest.json"))
            using (var lyricalManifestDoc = ReadJson(LyricalPackage + "/RuntimeSupport/runtime-manifest.json"))
            {
                var expectedSha = lyricalManifestDoc.RootElement.GetProperty("artifactSha256").GetString();
                var raw = adoptionDoc.RootElement.GetRawText();
                Assert.True(raw.IndexOf("\"artifactSha256\":\"" + expectedSha + "\"", StringComparison.Ordinal) >= 0
                    || raw.IndexOf("\"artifactSha256\": \"" + expectedSha + "\"", StringComparison.Ordinal) >= 0);
                Assert.True(raw.IndexOf("supportedRmwImplementations", StringComparison.Ordinal) >= 0);
                Assert.True(raw.IndexOf("rmw_zenoh_cpp", StringComparison.Ordinal) >= 0);
                Assert.True(raw.IndexOf("rosgraph_msgs_assembly.dll", StringComparison.Ordinal) >= 0);
            }
        }

        [Fact]
        public void JazzyRuntimeRefreshContracts()
        {
            VerifyScriptContractPin();

            using (var doc = ReadJson(JazzyPackage + "/RuntimeSupport/runtime-manifest.json"))
            {
                var root = doc.RootElement;
                Assert.Equal("r2fu-jazzy-win64", root.GetProperty("runtimeId").GetString());
                Assert.Equal("jazzy", root.GetProperty("rosDistro").GetString());
                Assert.Equal("rmw_fastrtps_cpp", root.GetProperty("rmwImplementation").GetString());
                Assert.Equal(JazzyExpectedSha, root.GetProperty("artifactSha256").GetString());
                var delta = root.GetProperty("handoffInventoryDelta");
                Assert.True(delta.TryGetProperty("addedDlls", out _));
                Assert.True(delta.TryGetProperty("excludedTestTypesupportDlls", out var excludedProp));
                Assert.True(delta.TryGetProperty("assetCriticalBaseline", out var baselineProp));
                var deltaText = delta.GetRawText();
                foreach (var stale in new[]
                {
                    "test_msgs_complex_nested_key__rosidl_typesupport_c_native.dll",
                    "test_msgs_keyed_long__rosidl_typesupport_c_native.dll",
                    "test_msgs_keyed_string__rosidl_typesupport_c_native.dll",
                    "test_msgs_non_keyed_with_nested_key__rosidl_typesupport_c_native.dll",
                })
                {
                    Assert.True(excludedProp.GetRawText().IndexOf(stale, StringComparison.Ordinal) >= 0);
                }
                Assert.True(deltaText.IndexOf("tf2.dll", StringComparison.Ordinal) >= 0);
                Assert.True(deltaText.IndexOf("tf2_ros.dll", StringComparison.Ordinal) >= 0);
                Assert.True(deltaText.IndexOf("static_transform_broadcaster_node.dll", StringComparison.Ordinal) >= 0);
                Assert.True(deltaText.IndexOf("actionlib_msgs_assembly.dll", StringComparison.Ordinal) >= 0);
                Assert.True(deltaText.IndexOf("stereo_msgs_assembly.dll", StringComparison.Ordinal) >= 0);
                var baselineText = baselineProp.GetRawText();
                Assert.True(baselineText.IndexOf("rosgraph_msgs_assembly.dll", StringComparison.Ordinal) >= 0);
            }

            var jazzyRt = ParseTree(JazzyPackage + "/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs", R2fuEditorSymbols);
            var jazzyLife = ParseTree(JazzyPackage + "/Runtime/Ros2ForUnity/Scripts/Decomposed/ROS2ForUnity/ROS2ForUnity.Lifecycle.cs", R2fuEditorSymbols);
            var jazzyStrings = CollectStrings(jazzyRt);
            RequireLiteralPresent(jazzyStrings, "dev.unity2foxglove.ros2forunity.runtime.jazzy.win64");
            RequireLiteralPresent(jazzyStrings, "rmw_fastrtps_cpp");
            RequireLiteralPresent(jazzyStrings, "AMENT_PREFIX_PATH");
            RequireLiteralPresent(jazzyStrings, "RMW_IMPLEMENTATION");
            var jazzyIds = CollectIdentifiers(jazzyRt);
            foreach (var token in new[] { "SetStandaloneRmwImplementation", "SetProcessEnvironmentVariable", "_wputenv_s", "SetStandalonePrefixPath" })
            {
                Assert.Contains(token, jazzyIds);
            }
            var ctor = jazzyLife.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .FirstOrDefault(c => c.ParameterList.Parameters.Count == 0);
            Assert.NotNull(ctor);
            var initCall = ctor.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(inv => inv.Expression.ToString() == "Ros2cs.Init");
            Assert.NotNull(initCall);
            foreach (var callName in new[] { "SetStandalonePrefixPath", "SetStandaloneRmwImplementation", "SetEnvPathVariable" })
            {
                var before = ctor.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .FirstOrDefault(inv => inv.Expression.ToString() == callName);
                Assert.NotNull(before);
                Assert.True(before.SpanStart < initCall.SpanStart, callName + " must run before Ros2cs.Init");
            }

            VerifyRuntimeAsmdef(JazzyPackage + "/Runtime/Ros2ForUnity/Scripts/Unity2Foxglove.Ros2ForUnity.Runtime.JazzyWin64.asmdef");

            using (var doc = ReadJson(AdapterPackage + "/Compliance/ros2-for-unity-adoption-manifest.json"))
            {
                var raw = doc.RootElement.GetRawText();
                Assert.True(raw.IndexOf(JazzyExpectedSha, StringComparison.Ordinal) >= 0);
                Assert.True(raw.IndexOf("rosgraph_msgs_assembly.dll", StringComparison.Ordinal) >= 0);
                Assert.True(raw.IndexOf("rosgraph_msgs__rosidl_typesupport_fastrtps_c.dll", StringComparison.Ordinal) >= 0);
                Assert.True(raw.IndexOf("rosgraph_msgs__rosidl_typesupport_fastrtps_cpp.dll", StringComparison.Ordinal) >= 0);
            }

            VerifyUnityManifestLocalReference();
            AssertProjectCompiles("R2fuJazzyRuntimeRefreshValidation.cs");
        }

        [Fact]
        public void HumbleRuntimePackageContracts()
        {
            VerifyScriptContractPin();

            var humbleRt = ParseTree(HumblePackage + "/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs", R2fuEditorSymbols);
            var humbleLife = ParseTree(HumblePackage + "/Runtime/Ros2ForUnity/Scripts/Decomposed/ROS2ForUnity/ROS2ForUnity.Lifecycle.cs", R2fuEditorSymbols);
            var humbleComp = ParseTree(HumblePackage + "/Runtime/Ros2ForUnity/Scripts/ROS2UnityComponent.cs", R2fuEditorSymbols);

            RequireLiteralPresent(CollectStrings(humbleRt), "dev.unity2foxglove.ros2forunity.runtime.humble.win64");
            Assert.Contains(humbleLife.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ROS2UnityComponent.StopAllExecutorsForRosShutdown");
            Assert.Contains("StopAllExecutorsForRosShutdown", CollectIdentifiers(humbleComp));

            var ctor = humbleLife.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .FirstOrDefault(c => c.ParameterList.Parameters.Count == 0);
            Assert.NotNull(ctor);
            var integrityCall = ctor.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(inv => inv.Expression.ToString() == "CheckIntegrity");
            var distroCall = ctor.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(inv => inv.Expression.ToString() == "SetStandaloneRosDistro");
            Assert.NotNull(integrityCall);
            Assert.NotNull(distroCall);
            Assert.True(integrityCall.SpanStart < distroCall.SpanStart);
            Assert.Contains(humbleLife.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "AssemblyReloadEvents.beforeAssemblyReload"
                    && a.Right.ToString() == "BeforeAssemblyReload");
            Assert.Contains(humbleLife.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                    && a.Left.ToString() == "AssemblyReloadEvents.beforeAssemblyReload"
                    && a.Right.ToString() == "BeforeAssemblyReload");

            var dispose = RequireMethod(humbleLife, "Dispose");
            Assert.Contains(dispose.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "DestroyROS2ForUnity");
            Assert.Contains(dispose.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "GC.SuppressFinalize"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.ThisExpression));

            VerifyRuntimeAsmdef(HumblePackage + "/Runtime/Ros2ForUnity/Scripts/Unity2Foxglove.Ros2ForUnity.Runtime.HumbleWin64.asmdef");

            using (var doc = ReadJson(AdapterPackage + "/Compliance/ros2-for-unity-adoption-manifest.json"))
            {
                var planned = doc.RootElement.GetProperty("plannedRuntimePackages").EnumerateArray().Select(e => e.GetString()).ToList();
                var supported = doc.RootElement.GetProperty("supportedRuntimePackages").EnumerateArray()
                    .Select(e => e.GetProperty("packageName").GetString()).ToList();
                Assert.Contains("dev.unity2foxglove.ros2forunity.runtime.lyrical.ubuntu2604.x64", planned);
                Assert.DoesNotContain(planned, p => supported.Any(s => string.Equals(s, p, StringComparison.Ordinal)));
            }

            var selector = ParseTree(AdapterPackage + "/Editor/Ros2ForUnityRuntimeSelection.cs", R2fuEditorSymbols);
            var selectorDiscovery = ParseTree(AdapterPackage + "/Editor/Decomposed/Ros2ForUnityRuntimeSelection/Discovery.cs", R2fuEditorSymbols);
            var selectorIds = CollectIdentifiers(selector);
            var discoveryIds = CollectIdentifiers(selectorDiscovery);
            Assert.Contains("RuntimePackagePrefix", selectorIds);
            Assert.Contains("DiscoverCandidateRuntimes", discoveryIds);
            Assert.Contains("ReadManifestRuntimePackages", discoveryIds);
            Assert.Contains(selectorDiscovery.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "packageRosDistro"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "parts[0]");
            Assert.Contains(selectorDiscovery.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "Ros2ForUnityRuntimeCapabilityParser.Parse");
            RequireLiteralPresent(CollectStrings(selector), "Multiple ROS2 For Unity runtime packages");

            VerifyUnityManifestLocalReference();
            AssertProjectCompiles("R2fuHumbleRuntimePackageValidation.cs");
        }

        private static void VerifyRuntimeAsmdef(string relPath)
        {
            using (var doc = ReadJson(relPath))
            {
                var root = doc.RootElement;
                Assert.Equal("Unity2Foxglove.Ros2ForUnity.Runtime", root.GetProperty("name").GetString());
                var platforms = root.GetProperty("includePlatforms").EnumerateArray().Select(e => e.GetString()).ToList();
                Assert.Contains("WindowsStandalone64", platforms);
                if (root.TryGetProperty("autoReferenced", out var autoRef))
                {
                    Assert.True(autoRef.GetBoolean());
                }
            }
        }

        private static void VerifyNativeAsmdef(string relPath)
        {
            using (var doc = ReadJson(relPath))
            {
                var root = doc.RootElement;
                var refs = root.GetProperty("references").EnumerateArray().Select(e => e.GetString()).ToList();
                var defines = root.GetProperty("defineConstraints").EnumerateArray().Select(e => e.GetString()).ToList();
                Assert.Contains("Unity2Foxglove.Ros2ForUnity.Runtime", refs);
                Assert.Contains("UNITY2FOXGLOVE_ROS2_FOR_UNITY", defines);
            }
        }

        private static void VerifyUnityManifestLocalReference()
        {
            const string prefix = "dev.unity2foxglove.ros2forunity.runtime.";
            string activeRuntimePackage;
            using (var doc = ReadJson("Unity2Foxglove/Packages/manifest.json"))
            {
                var deps = doc.RootElement.GetProperty("dependencies");
                var matches = deps.EnumerateObject()
                    .Where(p => p.Name.StartsWith(prefix, StringComparison.Ordinal))
                    .ToList();
                Assert.Single(matches);
                activeRuntimePackage = matches[0].Name;
                Assert.Equal("file:../../Packages/" + activeRuntimePackage, matches[0].Value.GetString());
            }

            using (var lockDoc = ReadJson("Unity2Foxglove/Packages/packages-lock.json"))
            {
                var deps = lockDoc.RootElement.GetProperty("dependencies");
                var lockMatches = deps.EnumerateObject()
                    .Where(p => p.Name.StartsWith(prefix, StringComparison.Ordinal))
                    .ToList();
                Assert.Single(lockMatches);
                Assert.Equal(activeRuntimePackage, lockMatches[0].Name);
                Assert.Equal("file:../../Packages/" + activeRuntimePackage, lockMatches[0].Value.GetProperty("version").GetString());
                Assert.Equal("local", lockMatches[0].Value.GetProperty("source").GetString());
            }

            using (var runtimeDoc = ReadJson("Packages/" + activeRuntimePackage + "/RuntimeSupport/runtime-manifest.json"))
            {
                var expectedId = "r2fu-" + activeRuntimePackage.Substring(prefix.Length).Replace('.', '-');
                Assert.Equal(expectedId, runtimeDoc.RootElement.GetProperty("runtimeId").GetString());
            }

            using (var settingsDoc = ReadJson("Unity2Foxglove/ProjectSettings/Unity2FoxgloveRos2ForUnitySettings.json"))
            {
                Assert.Equal(activeRuntimePackage, settingsDoc.RootElement.GetProperty("activeRuntimePackage").GetString());
            }

            var embeddedRoot = RepoPath("Unity2Foxglove/Packages");
            var embeddedCandidates = Directory.Exists(embeddedRoot)
                ? Directory.GetDirectories(embeddedRoot, prefix + "*", SearchOption.TopDirectoryOnly)
                : Array.Empty<string>();
            Assert.Empty(embeddedCandidates);
        }

        private static void AssertProjectCompiles(string fileName)
        {
            var csproj = XDocument.Load(RepoPath("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj"));
            var includes = csproj.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .ToList();
            Assert.Contains(fileName, includes);
        }

        private static void VerifyScriptContractPin()
        {
            var fullPath = RepoPath(ScriptTestPath);
            var normalized = File.ReadAllText(fullPath, Encoding.UTF8).Replace("\r\n", "\n");
            using (var sha = SHA256.Create())
            {
                var digest = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(normalized)))
                    .Replace("-", string.Empty)
                    .ToLowerInvariant();
                Assert.Equal(ScriptTestSha256, digest);
            }

            var invLines = File.ReadAllLines(RepoPath("Scripts/release/regression_inventory.py"));
            var regLines = File.ReadAllLines(RepoPath("Scripts/release/regression_checks/test_regression_inventory.py"));
            Assert.True(invLines.Any(l => l.IndexOf("\"" + ScriptTestModule + "\"", StringComparison.Ordinal) >= 0));
            Assert.True(regLines.Any(l => l.IndexOf("\"" + ScriptTestModule + "\"", StringComparison.Ordinal) >= 0));
        }

        private static MethodDeclarationSyntax RequireMethod(SyntaxNode root, string methodName)
        {
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == methodName);
            Assert.NotNull(method);
            return method;
        }

        private static void AssertMemberAccess(SyntaxNode root, string target, string member)
        {
            Assert.Contains(root.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                ma => ma.Expression.ToString() == target && ma.Name.Identifier.ValueText == member);
        }

        private static void RequireLiteralPresent(List<string> literals, string needle)
        {
            Assert.True(literals.Any(s => s.IndexOf(needle, StringComparison.Ordinal) >= 0), "Missing literal: " + needle);
        }

        private static bool IsStringLiteral(ExpressionSyntax expr, string expected)
            => expr is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == expected;

        private static HashSet<string> CollectIdentifiers(SyntaxNode root)
            => new HashSet<string>(
                root.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.ValueText),
                StringComparer.Ordinal);

        private static List<string> CollectStrings(SyntaxNode root)
            => root.DescendantTokens()
                .Where(t => t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                .Select(t => t.ValueText)
                .ToList();

        private static JsonDocument ReadJson(string relPath)
            => JsonDocument.Parse(File.ReadAllBytes(RepoPath(relPath)));

        private static string RepoPath(string relativePath)
            => Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static SyntaxNode ParseTree(string relativePath, string[] symbols)
        {
            var fullPath = RepoPath(relativePath);
            var options = symbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(symbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetRoot();
        }
    }
}
