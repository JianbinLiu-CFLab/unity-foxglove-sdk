// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Manager
// Purpose: Consolidated Manager contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Manager
{
    [Trait("Domain", "Manager")]
    public sealed class ManagerSessionContractsTests
    {
        [Fact]
        public void StartupAndProviderContracts()
        {
            var server = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs");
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

            var linkXml = XDocument.Load(RepoPath("Packages/backends/dev.terun.foxglove/Runtime/link.xml"));
            var preserved = new HashSet<string>(
                linkXml.Descendants("assembly")
                    .Where(e => string.Equals((string)e.Attribute("preserve"), "all", StringComparison.Ordinal))
                    .Select(e => (string)e.Attribute("fullname") ?? string.Empty),
                StringComparer.Ordinal);
            Assert.Contains("Unity.FoxgloveSDK.Proto", preserved);
            Assert.Contains("Google.Protobuf", preserved);

            var ros2Policy = ParseCSharp("Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2NativeOutputPolicy.cs", R2fuEditorSymbols);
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
                    && g.TypeArgumentList.Arguments[0].ToString() == "TerunRos2TransportProvider");

            var sharedClock = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveSharedSensorClock.cs");

            var providerTrees = ParseCSharpWithDecomposed(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Ros2Bridge/Ros2BridgeTransportProvider/Ros2BridgeTransportProvider.cs",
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
            var createRuntime = Assert.Single(tryCapture.DescendantNodes().OfType<LocalFunctionStatementSyntax>());
            Assert.True(createRuntime.ExpressionBody?.Expression is ObjectCreationExpressionSyntax created
                && created.Type.ToString() == "Ros2BridgeRuntime");
            Assert.Contains(tryCapture.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "runtime"
                    && v.Initializer?.Value is InvocationExpressionSyntax call
                    && call.Expression.ToString() == createRuntime.Identifier.ValueText);

            var managerProviders = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            var configure = GetMethod(managerProviders, "ConfigureTerunTransports");
            var configureTrivia = string.Concat(configure.GetLeadingTrivia().Select(t => t.ToString()));
            Assert.Contains("Active snapshots are", configureTrivia, StringComparison.Ordinal);
            Assert.Contains("immutable and are not recaptured.", configureTrivia, StringComparison.Ordinal);
            Assert.Contains(managerProviders.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Declaration.Type.ToString() == "TerunTransportSessionSnapshot"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_activeTerunTransportSession"));
            var providerIdentifiers = new HashSet<string>(
                managerProviders.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken))
                    .Select(t => t.ValueText),
                StringComparer.Ordinal);
            Assert.DoesNotContain("_ros2BridgeNamespace", providerIdentifiers);
        }

        [Fact]
        public void LifecycleHotPathContracts()
        {
            foreach (var symbols in new[] { R2fuEditorSymbols, R2fuPlayerSymbols })
            {
                var gate = ParseCSharp("Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityNativeBridgeLifecycleGate.cs", symbols);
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

            var diagnostics = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Diagnostics.cs");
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

            var replayState = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/ReplayRuntimeState.cs");
            var replayFields = new HashSet<string>(
                replayState.DescendantNodes().OfType<FieldDeclarationSyntax>()
                    .Where(f => f.Modifiers.Any(SyntaxKind.InternalKeyword) && f.Declaration.Type.ToString() == "string")
                    .SelectMany(f => f.Declaration.Variables)
                    .Select(v => v.Identifier.ValueText),
                StringComparer.Ordinal);
            Assert.Contains("CachedResolvedReplayFilePath", replayFields);
            Assert.Contains("CachedReplayFilePathInput", replayFields);

            var manager = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs");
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

            var managerEditor = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            Assert.Contains(managerEditor.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_remoteMcapFileServerTokenProperty"));
            var mcapEditor = ParseCSharp("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.Mcap.cs");
            Assert.Contains(mcapEditor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "DrawPasswordProperty"
                    && inv.ArgumentList.Arguments.Count == 2
                    && IsStringLiteral(inv.ArgumentList.Arguments[0].Expression, "_remoteMcapFileServerToken")
                    && IsStringLiteral(inv.ArgumentList.Arguments[1].Expression, "Bearer Token"));

            var server = ParseCSharp("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs");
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

        }

        private static readonly string[] R2fuEditorSymbols = { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };

        private static readonly string[] R2fuPlayerSymbols = { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };

        private static readonly string[] UnityPlayerSymbols = { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE_WIN" };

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
                else
                {
                    var options = preprocessorSymbols == null
                        ? CSharpParseOptions.Default
                        : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
                    foreach (var file in Directory.GetFiles(dir, stem + ".*.cs").OrderBy(p => p, StringComparer.Ordinal))
                        result.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(file), options, path: file).GetRoot());
                }
            }
            return result;
        }
    }
}
