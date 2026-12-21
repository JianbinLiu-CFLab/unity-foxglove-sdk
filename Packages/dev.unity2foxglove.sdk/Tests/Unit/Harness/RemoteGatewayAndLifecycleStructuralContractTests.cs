// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, JSON, XML, and script-binding structural contracts for Remote Gateway (Phase 171), Phase 140-1, and Phase 164-2.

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
    public sealed class RemoteGatewayAndLifecycleStructuralContractTests
    {
        private const string ScriptContractTestPath = "Scripts/smoke/ros2/regression_checks/test_gateway_and_governance_script_contracts.py";
        private const string ScriptContractTestModule = "Scripts.smoke.ros2.regression_checks.test_gateway_and_governance_script_contracts";
        private const string ScriptContractTestSha256 = "9d607e35ae86b6d36eb1ca5f70101c4723133ea63ded021dafbdbd3745cdad35";

        private static readonly string[] R2fuEditorSymbols = { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };
        private static readonly string[] R2fuPlayerSymbols = { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };
        private static readonly string[] UnityPlayerSymbols = { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE_WIN" };

        [Fact]
        public void RemoteGatewayPackageAndBoundaryContracts()
        {
            const string pkgRoot = "Packages/dev.unity2foxglove.remotegateway.win64";
            using (var asmdef = JsonDocument.Parse(File.ReadAllBytes(RepoPath(pkgRoot + "/Runtime/Unity.FoxgloveSDK.RemoteGateway.asmdef"))))
            {
                Assert.Equal("Unity.FoxgloveSDK.RemoteGateway", asmdef.RootElement.GetProperty("name").GetString());
                var references = asmdef.RootElement.GetProperty("references").EnumerateArray().Select(e => e.GetString()).ToList();
                Assert.Contains("Unity.FoxgloveSDK", references);
                var platforms = asmdef.RootElement.GetProperty("includePlatforms").EnumerateArray().Select(e => e.GetString()).ToList();
                Assert.Contains("Editor", platforms);
                Assert.Contains("WindowsStandalone64", platforms);
            }

            using (var manifest = JsonDocument.Parse(File.ReadAllBytes(RepoPath(pkgRoot + "/Runtime/Plugins/Windows/x86_64/foxglove-gateway-native-artifact.json"))))
            {
                Assert.Equal("remote-access", manifest.RootElement.GetProperty("features").GetString());
                Assert.False(string.IsNullOrWhiteSpace(manifest.RootElement.GetProperty("sha256").GetString()));
                Assert.Equal(JsonValueKind.Array, manifest.RootElement.GetProperty("sideDependencies").ValueKind);
                Assert.True(manifest.RootElement.GetProperty("sideDependencies").GetArrayLength() > 0);
                Assert.Contains("intentionally not committed", manifest.RootElement.GetProperty("notes").GetString() ?? string.Empty, StringComparison.Ordinal);
            }

            AssertPythonRegressionPinnedAndRegistered(ScriptContractTestPath, ScriptContractTestModule, ScriptContractTestSha256);

            var mirrorContract = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Core/Routing/FoxgloveMirrorSink.cs");
            Assert.Contains(mirrorContract.DescendantNodes().OfType<InterfaceDeclarationSyntax>(),
                i => i.Identifier.ValueText == "IFoxgloveMirrorSink" && i.Modifiers.Any(SyntaxKind.PublicKeyword));

            var native = ParseCSharp(pkgRoot + "/Runtime/Native/RemoteGatewayNativeMethods.cs");
            AssertDllImportEntryPoint(native, "GatewayStart", "foxglove_gateway_start");
            AssertDllImportEntryPoint(native, "GatewayStop", "foxglove_gateway_stop");
            AssertDllImportEntryPoint(native, "ChannelLog", "foxglove_channel_log");

            var handle = ParseCSharp(pkgRoot + "/Runtime/Native/RemoteGatewayHandle.cs");
            var defaultCtor = handle.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .FirstOrDefault(c => c.ParameterList.Parameters.Count == 0);
            Assert.NotNull(defaultCtor);
            Assert.Contains(defaultCtor!.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_stop" && a.Right.ToString() == "RemoteGatewayNativeMethods.GatewayStop");
            var ptrCtor = handle.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .FirstOrDefault(c => c.ParameterList.Parameters.Count == 1
                    && c.ParameterList.Parameters[0].Type?.ToString() == "IntPtr");
            Assert.NotNull(ptrCtor);
            Assert.NotNull(ptrCtor!.Initializer);
            Assert.Contains(ptrCtor.Initializer!.ArgumentList.Arguments,
                arg => arg.Expression.ToString() == "RemoteGatewayNativeMethods.GatewayStop");
            var releaseHandle = GetMethod(handle, "ReleaseHandle");
            Assert.Contains(releaseHandle.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_stop"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "handle");

            var callbacks = ParseCSharp(pkgRoot + "/Runtime/Native/RemoteGatewayCallbacks.cs");
            Assert.Contains(callbacks.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Type.ToString() == "RemoteGatewayEventQueue"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_queue"));
            var onStatus = GetMethod(callbacks, "OnConnectionStatusChanged");
            Assert.Contains(onStatus.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "callbacks.Enqueue"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression is InvocationExpressionSyntax evt
                    && evt.Expression.ToString() == "RemoteGatewayEvent.ConnectionStatusChanged");
            var onMessage = GetMethod(callbacks, "OnMessageData");
            Assert.Contains(onMessage.AttributeLists.SelectMany(al => al.Attributes),
                a => a.Name.ToString() == "MonoPInvokeCallback"
                    && a.ArgumentList != null
                    && a.ArgumentList.Arguments.Count == 1
                    && a.ArgumentList.Arguments[0].Expression.ToString() == "typeof(RemoteGatewayNativeMethods.MessageDataCallback)");

            var dispose = GetMethod(callbacks, "Dispose");
            var exchangeIf = dispose.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(s => s.Condition is BinaryExpressionSyntax b
                    && b.IsKind(SyntaxKind.NotEqualsExpression)
                    && b.Left is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "Interlocked.Exchange"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "_disposed"
                    && inv.ArgumentList.Arguments[0].RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "1"
                    && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>().Any());
            var freeIf = dispose.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(s => s.Condition.ToString() == "_selfHandle.IsAllocated"
                    && s.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                        .Any(inv => inv.Expression.ToString() == "_selfHandle.Free"
                            && inv.ArgumentList.Arguments.Count == 0));
            Assert.NotNull(exchangeIf);
            Assert.NotNull(freeIf);
            Assert.True(exchangeIf!.Span.End < freeIf!.SpanStart,
                "RemoteGatewayCallbacks.Dispose must atomically latch _disposed before freeing _selfHandle.");
            Assert.Contains(dispose.DescendantTrivia(),
                t => t.ToString().Contains("blocking GatewayStop", StringComparison.Ordinal));

            foreach (var guardedName in new[] { "Enqueue", "ThrowIfDisposed" })
            {
                var guarded = GetMethod(callbacks, guardedName);
                Assert.Contains(guarded.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "Volatile.Read"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                        && inv.ArgumentList.Arguments[0].Expression.ToString() == "_disposed");
            }

            var getParams = GetMethod(callbacks, "OnGetParameters");
            Assert.Contains(getParams.DescendantTrivia(), t => t.ToString().Contains("V1 advertises outbound-only capabilities", StringComparison.Ordinal));
            Assert.Contains(getParams.DescendantTrivia(), t => t.ToString().Contains("Parameter requests are", StringComparison.Ordinal));
            Assert.Contains(getParams.DescendantNodes().OfType<ReturnStatementSyntax>(), r => r.Expression?.ToString() == "IntPtr.Zero");

            var setParams = GetMethod(callbacks, "OnSetParameters");
            Assert.Contains(setParams.DescendantTrivia(), t => t.ToString().Contains("V1 advertises outbound-only capabilities", StringComparison.Ordinal));
            Assert.Contains(setParams.DescendantTrivia(), t => t.ToString().Contains("Parameter mutations are", StringComparison.Ordinal));
            Assert.Contains(setParams.DescendantNodes().OfType<ReturnStatementSyntax>(), r => r.Expression?.ToString() == "IntPtr.Zero");

            var controller = ParseCSharp(pkgRoot + "/Runtime/FoxgloveRemoteGatewayController.cs");
            var stopGateway = GetMethod(controller, "StopGateway");
            var handleTry = stopGateway.DescendantNodes().OfType<TryStatementSyntax>()
                .FirstOrDefault(t => t.Block.Statements.Any(st => st.ToString() == "handle?.Dispose();")
                    && t.Finally != null
                    && t.Finally.DescendantNodes().OfType<ExpressionStatementSyntax>().Any(st => st.ToString() == "callbacks?.Dispose();")
                    && t.Finally.DescendantNodes().OfType<ExpressionStatementSyntax>().Any(st => st.ToString() == "_events = null;"));
            Assert.NotNull(handleTry);
            var callbacksStmt = handleTry!.Finally!.DescendantNodes().OfType<ExpressionStatementSyntax>()
                .First(st => st.ToString() == "callbacks?.Dispose();");
            var eventsStmt = handleTry.Finally.DescendantNodes().OfType<ExpressionStatementSyntax>()
                .First(st => st.ToString() == "_events = null;");
            Assert.True(callbacksStmt.Span.End < eventsStmt.SpanStart,
                "StopGateway must dispose callbacks before clearing _events.");

            AssertXmlCompileInclude("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj", "RemoteGatewayBoundaryValidation.cs");
        }

        [Fact]
        public void Phase140_1StartupAndProviderContracts()
        {
            var server = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var startServer = GetMethod(server, "StartServer");
            var startupTry = startServer.DescendantNodes().OfType<TryStatementSyntax>()
                .FirstOrDefault(t => t.Block.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv => inv.Expression.ToString() == "SetupRecording")
                    && t.Block.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv => inv.Expression.ToString() == "SetupReplay"));
            Assert.NotNull(startupTry);
            foreach (var setupCall in new[] { "SetupRecording", "SetupReplay" })
            {
                Assert.Contains(startupTry!.Block.DescendantNodes().OfType<IfStatementSyntax>(),
                    s => s.Condition is PrefixUnaryExpressionSyntax u
                        && u.IsKind(SyntaxKind.LogicalNotExpression)
                        && u.Operand is InvocationExpressionSyntax inv
                        && inv.Expression.ToString() == setupCall
                        && s.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                            .Any(c => c.Expression.ToString() == "CleanupStartupAfterFailure" && c.ArgumentList.Arguments.Count == 0));
            }
            Assert.Contains(startupTry!.Catches,
                c => c.Block.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "CleanupStartupAfterFailure" && inv.ArgumentList.Arguments.Count == 0));

            var cleanup = GetMethod(server, "CleanupStartupAfterFailure");
            Assert.Contains(cleanup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "FoxgloveManagerTeardownState.RunStartupCleanup"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[1].Expression is InvocationExpressionSyntax stepsCall
                    && stepsCall.Expression.ToString() == "CreateStartupCleanupSteps");
            var createSteps = GetMethod(server, "CreateStartupCleanupSteps");
            var stepCreations = createSteps.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                .Where(oc => oc.Type.ToString() == "FoxgloveManagerTeardownState.StartupCleanupStep")
                .ToList();
            Assert.Contains(stepCreations, oc => oc.ArgumentList?.Arguments.Count == 2 && oc.ArgumentList.Arguments[1].Expression.ToString() == "CleanupPendingRecordingSidecar");
            Assert.Contains(stepCreations, oc => oc.ArgumentList?.Arguments.Count == 2 && oc.ArgumentList.Arguments[1].Expression.ToString() == "RestoreLivePublishers");
            Assert.Contains(stepCreations, oc => oc.ArgumentList?.Arguments.Count == 2
                && oc.ArgumentList.Arguments[1].Expression is ParenthesizedLambdaExpressionSyntax lam
                && lam.Body.ToString() == "_runtime?.DisableRecording()");
            Assert.Contains(stepCreations, oc => oc.ArgumentList?.Arguments.Count == 2
                && oc.ArgumentList.Arguments[1].Expression is ParenthesizedLambdaExpressionSyntax lam
                && lam.Body.ToString() == "_runtime?.DisableReplay()");

            var linkXml = XDocument.Load(RepoPath("Packages/dev.unity2foxglove.sdk/Runtime/link.xml"));
            var preserved = new HashSet<string>(
                linkXml.Descendants("assembly")
                    .Where(e => string.Equals((string)e.Attribute("preserve"), "all", StringComparison.Ordinal))
                    .Select(e => (string)e.Attribute("fullname") ?? string.Empty),
                StringComparer.Ordinal);
            Assert.Contains("Unity.FoxgloveSDK.Proto", preserved);
            Assert.Contains("Google.Protobuf", preserved);

            var ros2Policy = ParseCSharp("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2NativeOutputPolicy.cs", R2fuEditorSymbols);
            Assert.Contains(ros2Policy.DescendantTrivia(),
                t => t.ToString().Contains("Unity main thread", StringComparison.Ordinal));
            var enabledProp = ros2Policy.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .FirstOrDefault(p => p.Identifier.ValueText == "Enabled");
            Assert.NotNull(enabledProp);
            Assert.Contains(enabledProp!.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Expression.ToString() == "Object"
                    && ma.Name is GenericNameSyntax g
                    && g.Identifier.ValueText == "FindObjectsByType"
                    && g.TypeArgumentList.Arguments.Count == 1
                    && g.TypeArgumentList.Arguments[0].ToString() == "FoxgloveManager");
            Assert.Contains(enabledProp.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name is GenericNameSyntax g
                    && g.Identifier.ValueText == "GetComponent"
                    && g.TypeArgumentList.Arguments.Count == 1
                    && g.TypeArgumentList.Arguments[0].ToString() == "FoxRunRos2TransportProvider");

            var sharedClock = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveSharedSensorClock.cs");
            var clockTrivia = string.Concat(sharedClock.DescendantTrivia().Select(t => t.ToString()));
            Assert.Contains("main-thread-only", clockTrivia, StringComparison.Ordinal);
            Assert.Contains("not synchronized", clockTrivia, StringComparison.Ordinal);

            var providerTrees = ParseCSharpWithDecomposed(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgeTransportProvider.cs",
                UnityPlayerSymbols);
            var providerFields = providerTrees.SelectMany(t => t.DescendantNodes().OfType<FieldDeclarationSyntax>()).ToList();
            Assert.Contains(providerFields, f => f.AttributeLists.SelectMany(al => al.Attributes).Any(a => a.Name.ToString() == "SerializeField")
                && f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                && f.Declaration.Type.ToString() == "string"
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_host"
                    && v.Initializer != null
                    && IsStringLiteral(v.Initializer.Value, "127.0.0.1")));
            Assert.Contains(providerFields, f => f.AttributeLists.SelectMany(al => al.Attributes).Any(a => a.Name.ToString() == "SerializeField")
                && f.AttributeLists.SelectMany(al => al.Attributes).Any(a => a.Name.ToString() == "Min"
                    && a.ArgumentList != null
                    && a.ArgumentList.Arguments.Count == 1
                    && a.ArgumentList.Arguments[0].Expression.ToString() == "1")
                && f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                && f.Declaration.Type.ToString() == "int"
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_port"
                    && v.Initializer?.Value.ToString() == "8767"));
            var tryCapture = FindMethod(providerTrees, "TryCaptureSession");
            Assert.True(tryCapture.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.Equal("bool", tryCapture.ReturnType.ToString());
            Assert.Contains(tryCapture.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "runtime"
                    && v.Initializer?.Value is ObjectCreationExpressionSyntax oc
                    && oc.Type.ToString() == "Ros2BridgeRuntime");

            var publishMethod = providerTrees.SelectMany(t => t.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .FirstOrDefault(m => m.Modifiers.Any(SyntaxKind.PublicKeyword)
                    && m.ReturnType.ToString() == "FoxRunTransportPublishResult"
                    && m.Identifier.ValueText == "Publish");
            Assert.NotNull(publishMethod);
            var qosVar = publishMethod!.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .FirstOrDefault(v => v.Identifier.ValueText == "qos"
                    && v.Initializer?.Value.ToString() == "ResolveQos(route.DeliveryPolicy)");
            Assert.NotNull(qosVar);
            var guardChecks = new[]
            {
                "runtime == null",
                "route.MessageEncoding",
                "string.IsNullOrWhiteSpace",
                "route.SchemaEncoding"
            };
            foreach (var needle in guardChecks)
            {
                var guardIf = publishMethod.DescendantNodes().OfType<IfStatementSyntax>()
                    .FirstOrDefault(s => s.Condition.ToString().Contains(needle, StringComparison.Ordinal)
                        && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>().Any());
                Assert.NotNull(guardIf);
                Assert.True(guardIf!.Span.End < qosVar!.SpanStart,
                    "Publish must reject early on '" + needle + "' before resolving QoS.");
            }

            var managerProviders = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunTransportProviders.cs");
            var configure = GetMethod(managerProviders, "ConfigureFoxRunTransports");
            var configureTrivia = string.Concat(configure.GetLeadingTrivia().Select(t => t.ToString()));
            Assert.Contains("Active snapshots are", configureTrivia, StringComparison.Ordinal);
            Assert.Contains("immutable and are not recaptured.", configureTrivia, StringComparison.Ordinal);
            Assert.Contains(managerProviders.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Declaration.Type.ToString() == "FoxRunTransportSessionSnapshot"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_activeFoxRunTransportSession"));
            var providerIdentifiers = new HashSet<string>(
                managerProviders.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken))
                    .Select(t => t.ValueText),
                StringComparer.Ordinal);
            Assert.DoesNotContain("_ros2BridgeNamespace", providerIdentifiers);
        }

        [Fact]
        public void Phase164_2LifecycleHotPathContracts()
        {
            foreach (var symbols in new[] { R2fuEditorSymbols, R2fuPlayerSymbols })
            {
                var gate = ParseCSharp("Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityNativeBridgeLifecycleGate.cs", symbols);
                Assert.Contains(gate.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                    c => c.Identifier.ValueText == "Ros2ForUnityNativeBridgeLifecycleGate"
                        && c.Modifiers.Any(SyntaxKind.InternalKeyword)
                        && c.Modifiers.Any(SyntaxKind.StaticKeyword));
                var gateFields = new HashSet<string>(
                    gate.DescendantNodes().OfType<FieldDeclarationSyntax>()
                        .SelectMany(f => f.Declaration.Variables)
                        .Select(v => v.Identifier.ValueText),
                    StringComparer.Ordinal);
                Assert.Contains("_lastRefreshedActiveSceneHandle", gateFields);
                Assert.Contains("_unsafeSceneHandles", gateFields);
                Assert.Contains(gate.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                    p => p.Identifier.ValueText == "IsActiveSceneCacheCurrent");
                var buildUnsafe = GetMethod(gate, "BuildUnsafeSceneHandles");
                Assert.NotNull(buildUnsafe);
                var reset = GetMethod(gate, "ResetForSubsystemRegistration");
                Assert.Contains(reset.AttributeLists.SelectMany(al => al.Attributes),
                    a => a.Name.ToString() == "RuntimeInitializeOnLoadMethod"
                        && a.ArgumentList != null
                        && a.ArgumentList.Arguments.Any(arg => arg.Expression.ToString() == "RuntimeInitializeLoadType.SubsystemRegistration"));

                if (symbols == R2fuEditorSymbols)
                {
                    var stateChanged = GetMethod(gate, "OnEditorPlayModeStateChanged");
                    Assert.Contains(stateChanged.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                        a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                            && a.Left.ToString() == "EditorApplication.update"
                            && a.Right.ToString() == "OnEditorUpdateUntilPlayModeStable");
                    var onUpdate = GetMethod(gate, "OnEditorUpdateUntilPlayModeStable");
                    Assert.Contains(onUpdate.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                        a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                            && a.Left.ToString() == "EditorApplication.update"
                            && a.Right.ToString() == "OnEditorUpdateUntilPlayModeStable");
                    Assert.Contains(onUpdate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                        inv => inv.Expression.ToString() == "RefreshSceneStateIfNeeded" && inv.ArgumentList.Arguments.Count == 0);
                    Assert.Contains(onUpdate.DescendantNodes().OfType<IfStatementSyntax>(),
                        s => s.Condition.ToString() == "!_isStablePlayModeScene || IsHardEditorShutdownWindow"
                            && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>().Any());
                }
            }

            var diagnostics = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Diagnostics.cs");
            var recordStall = GetMethod(diagnostics, "RecordFrameStallDiagnosticsIfNeeded");
            var disabledBranch = recordStall.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(s => s.Condition.ToString() == "!_frameStallDiagnosticsEnabled");
            Assert.NotNull(disabledBranch);
            Assert.Contains(disabledBranch!.Statement.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "_statisticsState.FrameStallDiagnosticsWasEnabled"
                    && s.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Any(inv =>
                        inv.Expression.ToString() == "_statisticsState.ResetFrameStallDiagnostics" && inv.ArgumentList.Arguments.Count == 0)
                    && s.Statement.DescendantNodesAndSelf().OfType<AssignmentExpressionSyntax>().Any(a =>
                        a.Left.ToString() == "_statisticsState.FrameStallDiagnosticsWasEnabled"
                        && a.Right.IsKind(SyntaxKind.FalseLiteralExpression)));

            var replayState = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/ReplayRuntimeState.cs");
            var replayFields = new HashSet<string>(
                replayState.DescendantNodes().OfType<FieldDeclarationSyntax>()
                    .Where(f => f.Modifiers.Any(SyntaxKind.InternalKeyword) && f.Declaration.Type.ToString() == "string")
                    .SelectMany(f => f.Declaration.Variables)
                    .Select(v => v.Identifier.ValueText),
                StringComparer.Ordinal);
            Assert.Contains("CachedResolvedReplayFilePath", replayFields);
            Assert.Contains("CachedReplayFilePathInput", replayFields);

            var manager = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            Assert.Contains(manager.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "ReplayRuntimeState"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_replayState"
                        && v.Initializer?.Value.ToString() == "new ReplayRuntimeState()"));
            var onValidate = GetMethod(manager, "OnValidate");
            Assert.Contains(onValidate.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "InvalidateResolvedReplayFilePathCache" && inv.ArgumentList.Arguments.Count == 0);
            Assert.Contains(manager.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PublicKeyword)
                    && f.Modifiers.Any(SyntaxKind.ConstKeyword)
                    && f.Declaration.Type.ToString() == "string"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "RemoteMcapFileServerTokenEnvironmentVariable"
                        && v.Initializer != null
                        && IsStringLiteral(v.Initializer.Value, "FOXGLOVE_REMOTE_MCAP_TOKEN")));
            Assert.Contains(manager.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.AttributeLists.SelectMany(al => al.Attributes).Any(a => a.Name.ToString() == "SerializeField")
                    && f.AttributeLists.SelectMany(al => al.Attributes).Any(a => a.Name.ToString() == "HideInInspector")
                    && f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Declaration.Type.ToString() == "string"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_remoteMcapFileServerToken"
                        && v.Initializer != null
                        && IsStringLiteral(v.Initializer.Value, string.Empty)));

            var managerEditor = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.cs");
            Assert.Contains(managerEditor.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_remoteMcapFileServerTokenProperty"));
            var mcapEditor = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            Assert.Contains(mcapEditor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "DrawPasswordProperty"
                    && inv.ArgumentList.Arguments.Count == 2
                    && IsStringLiteral(inv.ArgumentList.Arguments[0].Expression, "_remoteMcapFileServerToken")
                    && IsStringLiteral(inv.ArgumentList.Arguments[1].Expression, "Bearer Token"));

            var server = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var stopServer = server.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == "StopServer" && m.ParameterList.Parameters.Count == 1);
            Assert.NotNull(stopServer);
            var notRunningIf = stopServer!.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(s => s.Condition.ToString() == "!IsRunning");
            Assert.NotNull(notRunningIf);
            var detachCall = notRunningIf!.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(inv => inv.Expression.ToString() == "DetachRuntimeForwarders"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "_runtime?.Session");
            var earlyReturnIf = notRunningIf.Statement.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(s => s.Condition.ToString().Contains("_runtime?.Session != null", StringComparison.Ordinal)
                    && s.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>().Any());
            Assert.NotNull(detachCall);
            Assert.NotNull(earlyReturnIf);
            Assert.True(detachCall!.Span.End < earlyReturnIf!.SpanStart,
                "StopServer must detach runtime forwarders before the not-running early return.");

            AssertXmlCompileInclude("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj", "Phase164_2Validation.cs");
        }

        private static void AssertDllImportEntryPoint(SyntaxNode root, string methodName, string entryPoint)
        {
            var method = GetMethod(root, methodName);
            Assert.Contains(method.AttributeLists.SelectMany(al => al.Attributes),
                a => a.Name.ToString() == "DllImport"
                    && a.ArgumentList != null
                    && a.ArgumentList.Arguments.Any(arg =>
                        arg.NameEquals?.Name.Identifier.ValueText == "EntryPoint"
                        && IsStringLiteral(arg.Expression, entryPoint)));
        }

        private static void AssertPythonRegressionPinnedAndRegistered(string relativePath, string moduleName, string expectedLfSha256)
        {
            var fullPath = RepoPath(relativePath);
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

            var invPath = RepoPath("Scripts/release/regression_inventory.py");
            var invText = File.ReadAllText(invPath, Encoding.UTF8);
            var marker = "\"portable-regression-tooling\": (";
            var start = invText.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(start >= 0);
            var end = invText.IndexOf("),", start, StringComparison.Ordinal);
            Assert.True(end > start);
            Assert.Contains("\"" + moduleName + "\"", invText.Substring(start, end - start), StringComparison.Ordinal);

            var regTestText = File.ReadAllText(RepoPath("Scripts/release/regression_checks/test_regression_inventory.py"), Encoding.UTF8);
            Assert.Contains("\"" + moduleName + "\"", regTestText, StringComparison.Ordinal);
        }

        private static void AssertXmlCompileInclude(string relativePath, string expectedInclude)
        {
            var doc = XDocument.Load(RepoPath(relativePath));
            Assert.Contains(doc.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => string.Equals((string)e.Attribute("Include"), expectedInclude, StringComparison.Ordinal));
        }

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
        {
            var method = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .FirstOrDefault(m => m.Identifier.ValueText == name);
            Assert.NotNull(method);
            return method!;
        }

        private static MethodDeclarationSyntax FindMethod(IReadOnlyList<SyntaxNode> roots, string name)
        {
            var method = roots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .FirstOrDefault(m => m.Identifier.ValueText == name);
            Assert.NotNull(method);
            return method!;
        }

        private static bool IsStringLiteral(ExpressionSyntax expression, string expected)
            => expression is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == expected;

        private static string RepoPath(string relativePath)
            => Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static SyntaxNode ParseCSharp(string relativePath, string[] preprocessorSymbols = null)
        {
            var fullPath = RepoPath(relativePath);
            var options = preprocessorSymbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetRoot();
        }

        private static List<SyntaxNode> ParseCSharpWithDecomposed(string relativePath, string[] preprocessorSymbols = null)
        {
            var result = new List<SyntaxNode> { ParseCSharp(relativePath, preprocessorSymbols) };
            var fullPath = RepoPath(relativePath);
            var dir = Path.GetDirectoryName(fullPath);
            var stem = Path.GetFileNameWithoutExtension(fullPath);
            if (dir != null)
            {
                var decomposed = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposed))
                {
                    var options = preprocessorSymbols == null
                        ? CSharpParseOptions.Default
                        : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
                    foreach (var file in Directory.GetFiles(decomposed, "*.cs").OrderBy(p => p, StringComparer.Ordinal))
                        result.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(file), options, path: file).GetRoot());
                }
            }
            return result;
        }
    }
}
