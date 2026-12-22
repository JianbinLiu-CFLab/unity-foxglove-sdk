// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, XML, and structured source contracts for ROS2 string smoke, Bridge health/duplex probes, R2FU transform clamp, and FoxRun schema-info drift gating.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for ROS2 string smoke acceptance, ROS2 Bridge health
    /// and bidirectional duplex probes, R2FU transform timestamp clamping, and FoxRun
    /// schema-info generation and drift gating.
    /// </summary>
    public sealed class Ros2SmokeBridgeAndSchemaRegistryStructuralContractTests
    {
        private const string SmokeScriptRelPath =
            "Scripts/smoke/ros2/regression_checks/test_ros2_smoke_rviz_and_bridge_script_contracts.py";

        private const string SmokeScriptSha256 =
            "d051ef1e63f64d28737cfae4fc4c0bae8cd43bd27526a7f2d06fb4ef85a86e64";

        private const string TestsCsprojRelPath =
            "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj";

        private static readonly string[] EditorR2fuWinSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_EDITOR",
            "UNITY_EDITOR_WIN",
            "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
        };

        private static readonly string[] EditorSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY_EDITOR",
            "UNITY_EDITOR_WIN",
        };

        private static readonly string[] R2fuSymbols =
        {
            "UNITY_5_3_OR_NEWER",
            "UNITY2FOXGLOVE_ROS2_FOR_UNITY",
        };

        /// <summary>
        /// Verifies the string smoke batch acceptance driver, topic/node constants,
        /// direct-mode wiring, inbound count reporting, and Python contract pin.
        /// </summary>
        [Fact]
        public void StringSmokeBatchAcceptanceContractsHold()
        {
            AssertPinnedScriptHash();

            var root = ParseSyntax(
                "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase110StringSmokeBatchAcceptance.cs",
                EditorR2fuWinSymbols);

            AssertStringConst(root, "ScenePath", "Assets/Scenes/Phase110Acceptance.unity");
            AssertStringConst(root, "NodeName", "unity2foxglove_phase110");
            AssertStringConst(root, "OutTopic", "/unity2foxglove/ros2forunity/string/out");
            AssertStringConst(root, "InTopic", "/unity2foxglove/ros2forunity/string/in");
            AssertStringConst(root, "DirectModeTrueToken", "DIRECT_MODE=True");
            AssertStringConst(root, "DirectModeFalseToken", "DIRECT_MODE=False");

            var directField = FindFieldVar(root, "_directMode");
            var directDecl = (FieldDeclarationSyntax)directField.Parent.Parent;
            Assert.Contains(directDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(directDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.DoesNotContain(directDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("bool", directDecl.Declaration.Type.ToString());

            var runnerCtor = root.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .First(c => c.Identifier.ValueText == "BatchRunner");
            Assert.Contains(runnerCtor.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_directMode"
                    && a.Right is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "ReadBool"
                    && inv.ArgumentList.Arguments.Count == 2
                    && ExtractStringLiteral(inv.ArgumentList.Arguments[0].Expression) == "UNITY2FOXGLOVE_PHASE110_STRING_SMOKE_DIRECT");

            var start = FindDeclaredMethod(root, "Start");
            Assert.Contains(start.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.Log"
                    && i.ArgumentList.Arguments.ToString().Contains("UNITY2FOXGLOVE_PHASE110_INITIAL_PATH_CLEAN=", StringComparison.Ordinal)
                    && i.ArgumentList.Arguments.ToString().Contains("!ContainsMachineRosPath(runner._initialPath)", StringComparison.Ordinal));
            Assert.Contains(start.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "ContainsMachineRosPath(runner._initialPath)");

            var configure = FindDeclaredMethod(root, "ConfigureSmoke");
            Assert.Contains(configure.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith("FindFirstObjectByType<Phase110Ros2ForUnityStringSmoke>", StringComparison.Ordinal));

            var tick = FindDeclaredMethod(root, "Tick");
            Assert.Contains(tick.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "received"
                    && v.Initializer != null
                    && v.Initializer.Value.ToString() == "_smoke.ReceivedCount");
            Assert.Contains(tick.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Pass"
                    && i.ArgumentList.Arguments.Count == 3
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "received");

            var pass = FindDeclaredMethod(root, "Pass");
            Assert.Contains(pass.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.Log"
                    && i.ArgumentList.Arguments.ToString().Contains("UNITY2FOXGLOVE_PHASE110_STRING_SMOKE_GREEN", StringComparison.Ordinal)
                    && i.ArgumentList.Arguments.ToString().Contains("\" received=\" + received", StringComparison.Ordinal));

            AssertCsprojCompileInclude("Phase110Validation.cs");
        }

        /// <summary>
        /// Verifies ROS2 Bridge sidecar health ping/pong separation, Inspector drawer ownership,
        /// immutable progress callback options, EditorPrefs persistence, and CLI option wiring.
        /// </summary>
        [Fact]
        public void Ros2BridgeHealthSidecarInspectorAndCliContractsHold()
        {
            const string bridgeSrc = "Tools/ros2_bridge/unity2foxglove_ros2_bridge/src";
            var protocolLines = File.ReadAllLines(ResolveRepoFile(bridgeSrc + "/u2r2_protocol.cpp"));
            var sessionLines = File.ReadAllLines(ResolveRepoFile(bridgeSrc + "/unity2foxglove_ros2_bridge/SessionWriter.inl"));
            var dispatchLines = File.ReadAllLines(ResolveRepoFile(bridgeSrc + "/unity2foxglove_ros2_bridge/ProtocolDispatchAndMainSupport.inl"));

            AssertLinesContain(protocolLines, "\"health_ping\"", "\"unsupported_protocol\"");
            AssertLinesContain(sessionLines, "read_raw_frame(", "parse_publish_frame(", "handle_health_ping(");
            AssertLinesContain(dispatchLines, "read_raw_frame(", "parse_publish_frame(", "handle_health_ping(", "\"health_pong\"");

            var parsePublishLines = ExtractCppFunctionLines(
                bridgeSrc + "/unity2foxglove_ros2_bridge/FramingAndParsing.inl",
                "BridgeFrame parse_publish_frame(");
            AssertLinesContain(parsePublishLines, "if (raw.payload.empty())", "\"reject frame: invalid payload length\"");

            var pongOkLines = ExtractCppFunctionLines(
                bridgeSrc + "/unity2foxglove_ros2_bridge/PublisherRuntime.inl",
                "void write_health_pong_ok(");
            AssertLinesContain(pongOkLines, "\"health_pong\"");

            var handlePingLines = ExtractCppFunctionLines(
                bridgeSrc + "/unity2foxglove_ros2_bridge/PublisherRuntime.inl",
                "void handle_health_ping(");
            AssertLinesContain(handlePingLines, "\"unsupported_protocol\"", "write_health_pong_ok(fd, request_id)");
            Assert.False(
                handlePingLines.Any(line => line.IndexOf("create_generic_publisher", StringComparison.Ordinal) >= 0),
                "handle_health_ping must not call create_generic_publisher");

            var providerDrawer = ParseSyntax(
                "Packages/dev.unity2foxglove.ros2bridge/Editor/Ros2BridgeProviderDrawer.cs",
                EditorSymbols);
            var healthField = FindFieldVar(providerDrawer, "_healthDrawer");
            var healthDecl = (FieldDeclarationSyntax)healthField.Parent.Parent;
            Assert.Contains(healthDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(healthDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.DoesNotContain(healthDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("Ros2BridgeHealthDrawer", healthDecl.Declaration.Type.ToString());
            var providerDraw = FindDeclaredMethod(providerDrawer, "Draw");
            Assert.Contains(providerDraw.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_healthDrawer.Draw"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "providerObject");

            var healthDrawer = ParseSyntax(
                "Packages/dev.unity2foxglove.ros2bridge/Editor/Ros2Bridge/Ros2BridgeHealthDrawer.cs",
                EditorSymbols);
            var healthLiterals = CollectStringLiterals(healthDrawer);
            Assert.Contains("ROS2 Bridge Health", healthLiterals);
            Assert.Contains("Check ROS2 Bridge", healthLiterals);
            Assert.Contains("Choose ros2", healthLiterals);

            var startCheck = FindDeclaredMethod(healthDrawer, "StartHealthCheck");
            Assert.Contains(startCheck.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Task.Run");
            Assert.Contains(startCheck.DescendantNodes().OfType<ArgumentSyntax>(),
                arg => arg.NameColon != null
                    && arg.NameColon.Name.Identifier.ValueText == "progress"
                    && arg.Expression is SimpleLambdaExpressionSyntax lambda
                    && lambda.Parameter.Identifier.ValueText == "progress");

            var editorPrefs = ParseSyntax(
                "Packages/dev.unity2foxglove.ros2bridge/Editor/Ros2Bridge/Ros2BridgeEditorPrefs.cs",
                EditorSymbols);
            Assert.Contains(editorPrefs.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "EditorPrefs");

            var healthOptions = ParseSyntax(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Diagnostics/Ros2BridgeHealthOptions.cs",
                Array.Empty<string>());
            var progressProp = healthOptions.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .First(p => p.Identifier.ValueText == "Progress");
            Assert.Contains(progressProp.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.DoesNotContain(progressProp.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("Action<Ros2BridgeHealthProgress>", progressProp.Type.ToString());
            Assert.NotNull(progressProp.AccessorList);
            Assert.Single(progressProp.AccessorList.Accessors);
            Assert.True(progressProp.AccessorList.Accessors[0].IsKind(SyntaxKind.GetAccessorDeclaration));

            var mainCore = ParseSyntax(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Program/MainCore.cs",
                Array.Empty<string>());
            Assert.Contains(mainCore.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "argSet.Contains"
                    && i.ArgumentList.Arguments.Count == 1
                    && ExtractStringLiteral(i.ArgumentList.Arguments[0].Expression) == "--phase97-health");

            var collectOptions = ParseSyntax(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/Decomposed/Program/CollectOptionValues.cs",
                Array.Empty<string>());
            var optLiterals = CollectStringLiterals(collectOptions);
            Assert.Contains("--json", optLiterals);
            Assert.Contains("--phase97-live", optLiterals);
            Assert.Contains("UNITY2FOXGLOVE_PHASE97_LIVE", optLiterals);
            Assert.Contains("--ros2", optLiterals);
            Assert.Contains("--host", optLiterals);
            Assert.Contains("--port", optLiterals);

            AssertCsprojCompileInclude("Phase97Validation.cs");
        }

        /// <summary>
        /// Verifies the ROS-free core generation fanout/origin boundary, reflection-free Bridge
        /// typed CDR generation, CMake/C++ duplex and origin probe contracts, and Python pin.
        /// </summary>
        [Fact]
        public void Ros2BridgeBidirectionalAuthorityAndDuplexProbeContractsHold()
        {
            AssertPinnedScriptHash();

            var coreFiles = CollectCSharpFiles(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.cs",
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/ClassFrameEmitter.cs",
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/Transport/FoxRunTransportContributions.cs");
            var coreRoots = coreFiles.Select(f => ParseSyntax(f, Array.Empty<string>())).ToList();

            Assert.Contains(coreRoots.SelectMany(r => r.DescendantNodes().OfType<ClassDeclarationSyntax>()),
                c => c.Identifier.ValueText == "FoxRunGeneratedTransportFanout"
                    && c.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword))
                    && c.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && c.Members.OfType<MethodDeclarationSyntax>().Any(m =>
                        m.Identifier.ValueText == "Publish"
                        && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.InternalKeyword))
                        && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                        && m.ReturnType.ToString() == "FoxRunGeneratedTransportFanoutResult"));

            Assert.Contains(coreRoots.SelectMany(r => CollectStringLiterals(r)),
                s => s.IndexOf("IFoxRunRemoteOwnershipSource", StringComparison.Ordinal) >= 0);

            var forbiddenCoreTokens = new[] { "Ros2Bridge", "Ros2Cdr", "U2R2" };
            foreach (var file in coreFiles)
            {
                var tokens = CollectSyntaxAndDisabledTokensFromFile(file);
                foreach (var forbidden in forbiddenCoreTokens)
                {
                    Assert.False(
                        tokens.Any(t => t.IndexOf(forbidden, StringComparison.Ordinal) >= 0),
                        $"Forbidden token {forbidden} found in {file}");
                }
            }

            var bridgeEmitterFiles = CollectCSharpFiles(
                "Packages/dev.unity2foxglove.ros2bridge/Editor/FoxRun/Ros2CustomCdrEmitter.cs",
                "Packages/dev.unity2foxglove.ros2bridge/Editor/FoxRun/Decomposed/FoxRunBridgeSourceEmitter/DispatchEmission.cs");
            var bridgeDir = Path.Combine(
                FindRepoRootDirectory(),
                "Packages/dev.unity2foxglove.ros2bridge/Editor/FoxRun/Decomposed/FoxRunBridgeSourceEmitter".Replace('/', Path.DirectorySeparatorChar));
            foreach (var extra in Directory.EnumerateFiles(bridgeDir, "*.cs", SearchOption.AllDirectories)
                         .OrderBy(p => p, StringComparer.Ordinal))
            {
                var rel = Path.GetRelativePath(FindRepoRootDirectory(), extra).Replace('\\', '/');
                if (!bridgeEmitterFiles.Contains(rel, StringComparer.Ordinal))
                    bridgeEmitterFiles.Add(rel);
            }
            var bridgeLiterals = bridgeEmitterFiles
                .SelectMany(f => CollectStringLiterals(ParseSyntax(f, new[] { "FOXRUN_BRIDGE_ANALYZER" })))
                .Concat(bridgeEmitterFiles
                    .SelectMany(f => CollectStringLiterals(ParseSyntax(f, Array.Empty<string>()))))
                .ToList();
            Assert.Contains(bridgeLiterals, s => s.IndexOf("IFoxRunBridgeGeneratedSubscribeSource", StringComparison.Ordinal) >= 0);
            Assert.Contains(bridgeLiterals, s => s.IndexOf("Ros2CdrDeserializerRegistry.TryGetByClrType", StringComparison.Ordinal) >= 0);
            Assert.Contains(bridgeLiterals, s => s.IndexOf("EnsureFullyConsumed", StringComparison.Ordinal) >= 0);

            foreach (var file in bridgeEmitterFiles)
            {
                Assert.False(
                    ContainsDottedReferenceOrLiteralInFile(file, "System", "Reflection"),
                    $"Forbidden System.Reflection reference found in {file}");
            }

            var providerSession = ParseSyntax(
                "Packages/dev.unity2foxglove.ros2bridge/Runtime/Schemas/Ros2Msg/Generated/Decomposed/Ros2BridgeTransportProvider/Session.cs",
                new[] { "UNITY_5_3_OR_NEWER" });
            Assert.Contains(providerSession.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => !f.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword))
                    && f.Declaration.Type.ToString() == "Ros2BridgeGeneratedSubscriptionRuntime");
            Assert.Contains(providerSession.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                o => o.Type.ToString() == "Ros2BridgeGeneratedSubscriptionRuntime");

            var cmakeLines = File.ReadAllLines(ResolveRepoFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/CMakeLists.txt"));
            AssertLinesContain(cmakeLines, "ament_add_gtest(test_generated_duplex");

            var originLines = File.ReadAllLines(ResolveRepoFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/test/test_origin_suppression.cpp"));
            AssertLinesContain(originLines, "take_serialized(", "publisher_gid", "ignore_local_publications = true");

            var duplexLines = File.ReadAllLines(ResolveRepoFile("Tools/ros2_bridge/unity2foxglove_ros2_bridge/test/test_generated_duplex.cpp"));
            AssertLinesContain(
                duplexLines,
                "GeneratedFoxgloveLogIsSuppressedLocallyAndForwardedExternally",
                "Phase181EnvelopeIsSuppressedLocallyAndForwardedExternally",
                "\"unity2foxglove_foxrun_interfaces_v1/msg/\"",
                "\"Phase181State48D288ED82F1Envelope\"");
        }

        /// <summary>
        /// Verifies the R2FU transform bridge int32 timestamp clamp warning contract,
        /// runtime validation csproj entry, and RViz/Zenoh Python contract pin.
        /// </summary>
        [Fact]
        public void R2fuTransformClampAndSampleHardeningContractsHold()
        {
            AssertPinnedScriptHash();

            var bridge = ParseSyntax(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityTransformNativeBridge.cs",
                R2fuSymbols);
            var warnedField = FindFieldVar(bridge, "_warnedTimestampClamp");
            var warnedDecl = (FieldDeclarationSyntax)warnedField.Parent.Parent;
            Assert.Contains(warnedDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(warnedDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("bool", warnedDecl.Declaration.Type.ToString());

            var populate = FindDeclaredMethod(bridge, "PopulateTfMessage");
            Assert.Contains(populate.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "transform.Header.Stamp.Sec"
                    && a.Right.ToString() == "ClampRosTimeSeconds(sec)");

            var clamp = FindDeclaredMethod(bridge, "ClampRosTimeSeconds");
            Assert.Contains(clamp.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(clamp.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("int", clamp.ReturnType.ToString());
            Assert.Single(clamp.ParameterList.Parameters);
            Assert.Equal("ulong", clamp.ParameterList.Parameters[0].Type.ToString());
            Assert.Equal("seconds", clamp.ParameterList.Parameters[0].Identifier.ValueText);
            Assert.Contains(clamp.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.LessThanOrEqualExpression)
                    && b.Left.ToString() == "seconds"
                    && b.Right.ToString() == "int.MaxValue");
            Assert.Contains(CollectStringLiterals(clamp),
                s => s.IndexOf("builtin_interfaces/Time int32 range", StringComparison.Ordinal) >= 0);
            Assert.Contains(clamp.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null && r.Expression.ToString() == "int.MaxValue");

            AssertCsprojCompileInclude("Phase163_33Validation.cs");
        }

        /// <summary>
        /// Verifies FoxRun schema-info writer invocation, Play Mode cancel-then-refresh ordering,
        /// build drift-gate ordering, subsystem-registration state reset, and csproj compilation.
        /// </summary>
        [Fact]
        public void FoxRunSchemaInfoGenerationAndDriftGateContractsHold()
        {
            var codegen = ParseSyntax(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunCodeGenerator.cs",
                EditorSymbols);
            Assert.Contains(codegen.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FoxRunSchemaInfoWriter.WriteGeneratedInfoFilesWithResult");
            Assert.NotNull(FindDeclaredMethod(codegen, "VerifyGeneratedSchemaInfoFiles"));
            Assert.NotNull(FindDeclaredMethod(codegen, "GenerateManifestAndSchemaInfoFilesOnly"));

            var playModeHook = ParseSyntax(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunManifestPlayModeHook.cs",
                EditorSymbols);
            var onPlayMode = FindDeclaredMethod(playModeHook, "OnPlayModeStateChanged");
            Assert.Contains(onPlayMode.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FoxrunCodeGenerator.GenerateManifestFilesOnlyWithResult");
            Assert.DoesNotContain(onPlayMode.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith("GenerateSourceFiles", StringComparison.Ordinal));
            Assert.DoesNotContain(onPlayMode.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "AssetDatabase.Refresh");
            Assert.Contains(CollectStringLiterals(onPlayMode),
                s => s.IndexOf("FoxRunSchemaInfo.g.cs changed before Play Mode", StringComparison.Ordinal) >= 0);
            var cancelAssign = onPlayMode.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .First(a => a.Left.ToString() == "EditorApplication.isPlaying"
                    && a.Right.ToString() == "false"
                    && a.Ancestors().OfType<IfStatementSyntax>()
                        .Any(s => s.Condition.ToString() == "refresh.SchemaInfoChanged"));
            var queueCall = onPlayMode.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "QueueSchemaInfoRefreshAfterPlayCancellation");
            Assert.True(cancelAssign.SpanStart < queueCall.SpanStart);

            var queueMethod = FindDeclaredMethod(playModeHook, "QueueSchemaInfoRefreshAfterPlayCancellation");
            Assert.Contains(queueMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression)
                    && a.Left.ToString() == "EditorApplication.delayCall"
                    && a.Right.ToString() == "RefreshSchemaInfoAfterPlayCancellation");

            var refreshMethod = FindDeclaredMethod(playModeHook, "RefreshSchemaInfoAfterPlayCancellation");
            Assert.Contains(refreshMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "AssetDatabase.Refresh"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "ImportAssetOptions.ForceSynchronousImport");

            var preprocess = ParseSyntax(
                "Packages/dev.unity2foxglove.sdk/Editor/FoxRun/FoxrunBuildPreprocess.cs",
                EditorSymbols);
            var onPreprocess = FindDeclaredMethod(preprocess, "OnPreprocessBuild");
            var generateCall = onPreprocess.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "FoxrunCodeGenerator.GenerateSourceFiles");
            var verifyCall = onPreprocess.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .First(i => i.Expression.ToString() == "FoxrunCodeGenerator.VerifyGeneratedSchemaInfoFiles");
            Assert.True(generateCall.SpanStart < verifyCall.SpanStart);

            var registry = ParseSyntax(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/FoxRunSchemaInfoRegistry.cs",
                R2fuSymbols);
            var resetMethod = FindDeclaredMethod(registry, "ResetForRuntimeLoad");
            Assert.Contains(resetMethod.AttributeLists.SelectMany(al => al.Attributes),
                attr => attr.Name.ToString().EndsWith("RuntimeInitializeOnLoadMethod", StringComparison.Ordinal)
                    && attr.ArgumentList != null
                    && attr.ArgumentList.Arguments.Any(a =>
                        a.Expression.ToString() == "UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration"
                        || a.Expression.ToString() == "RuntimeInitializeLoadType.SubsystemRegistration"));
            Assert.Contains(resetMethod.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ResetState");
            Assert.NotNull(FindDeclaredMethod(registry, "ResetState"));

            AssertCsprojCompileInclude("Phase113Validation.cs");
            AssertCsprojCompileInclude("../../Runtime/Components/FoxRun/FoxRun*.cs");
            AssertCsprojCompileInclude("../../Editor/FoxRun/FoxRunSchemaInfoWriter.cs");
        }

        private static void AssertPinnedScriptHash()
        {
            var raw = File.ReadAllBytes(ResolveRepoFile(SmokeScriptRelPath));
            var normalized = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(raw).Replace("\r\n", "\n"));
            using var sha = SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(normalized)).Replace("-", string.Empty).ToLowerInvariant();
            Assert.Equal(SmokeScriptSha256, actual);
        }

        private static void AssertCsprojCompileInclude(string includePath)
        {
            var doc = XDocument.Load(ResolveRepoFile(TestsCsprojRelPath));
            var compiles = doc.Descendants()
                .Where(e => e.Name.LocalName == "Compile")
                .Select(e => (string)e.Attribute("Include"))
                .Where(s => s != null);
            Assert.Contains(includePath, compiles);
        }

        private static void AssertStringConst(CompilationUnitSyntax root, string fieldName, string expected)
        {
            var variable = FindFieldVar(root, fieldName);
            var decl = (FieldDeclarationSyntax)variable.Parent.Parent;
            Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.ConstKeyword));
            Assert.NotNull(variable.Initializer);
            Assert.Equal(expected, ExtractStringLiteral(variable.Initializer.Value));
        }

        private static void AssertLinesContain(string[] lines, params string[] requiredFragments)
        {
            foreach (var fragment in requiredFragments)
            {
                Assert.True(
                    lines.Any(l => l.IndexOf(fragment, StringComparison.Ordinal) >= 0),
                    $"Missing required fragment: {fragment}");
            }
        }

        private static string[] ExtractCppFunctionLines(string relativePath, string headerPrefix)
        {
            var lines = File.ReadAllLines(ResolveRepoFile(relativePath));
            var start = Array.FindIndex(lines, l => l.IndexOf(headerPrefix, StringComparison.Ordinal) >= 0);
            Assert.True(start >= 0, $"Missing C++ function header: {headerPrefix}");
            var depth = 0;
            var opened = false;
            for (var i = start; i < lines.Length; i++)
            {
                foreach (var ch in lines[i])
                {
                    if (ch == '{')
                    {
                        depth++;
                        opened = true;
                    }
                    else if (ch == '}')
                    {
                        depth--;
                        if (opened && depth == 0)
                            return lines.Skip(start).Take(i - start + 1).ToArray();
                    }
                }
            }

            throw new InvalidOperationException($"Unclosed C++ function block: {headerPrefix}");
        }

        private static List<string> CollectCSharpFiles(params string[] primaryFiles)
        {
            var root = FindRepoRootDirectory();
            var result = new List<string>();
            foreach (var primary in primaryFiles)
            {
                result.Add(primary);
                var stem = Path.GetFileNameWithoutExtension(primary);
                var parent = Path.GetDirectoryName(primary)?.Replace('\\', '/') ?? string.Empty;
                var decomposed = Path.Combine(root, parent, "Decomposed", stem);
                if (Directory.Exists(decomposed))
                {
                    foreach (var file in Directory.EnumerateFiles(decomposed, "*.cs", SearchOption.AllDirectories)
                                 .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        result.Add(Path.GetRelativePath(root, file).Replace('\\', '/'));
                    }
                }
            }

            return result;
        }

        private static List<string> CollectSyntaxAndDisabledTokensFromFile(string relativePath)
        {
            var source = File.ReadAllText(ResolveRepoFile(relativePath)).Replace("\r\n", "\n");
            var tokens = new List<string>();
            var tree = CSharpSyntaxTree.ParseText(source);
            foreach (var token in tree.GetRoot().DescendantTokens(descendIntoTrivia: true))
            {
                if (token.IsKind(SyntaxKind.IdentifierToken)
                    || token.IsKind(SyntaxKind.StringLiteralToken)
                    || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                {
                    tokens.Add(token.ValueText);
                }
                else if (token.IsKind(SyntaxKind.DisabledTextTrivia))
                {
                    // Handled below via trivia inspection.
                }
            }

            foreach (var trivia in tree.GetRoot().DescendantTrivia(descendIntoTrivia: true))
            {
                if (!trivia.IsKind(SyntaxKind.DisabledTextTrivia))
                    continue;
                foreach (var sub in SyntaxFactory.ParseTokens(trivia.ToFullString()))
                {
                    if (sub.IsKind(SyntaxKind.IdentifierToken)
                        || sub.IsKind(SyntaxKind.StringLiteralToken)
                        || sub.IsKind(SyntaxKind.InterpolatedStringTextToken)
                        || sub.IsKind(SyntaxKind.InterpolatedStringToken))
                    {
                        tokens.Add(sub.IsKind(SyntaxKind.InterpolatedStringToken) ? sub.Text : sub.ValueText);
                    }
                }
            }

            return tokens;
        }

        private static bool ContainsDottedReferenceOrLiteralInFile(string relativePath, string firstSegment, string secondSegment)
        {
            var source = File.ReadAllText(ResolveRepoFile(relativePath)).Replace("\r\n", "\n");
            var dotted = firstSegment + "." + secondSegment;
            var tree = CSharpSyntaxTree.ParseText(source);
            if (TokenStreamContainsDottedReference(
                    tree.GetRoot().DescendantTokens(descendIntoTrivia: false),
                    firstSegment,
                    secondSegment,
                    dotted))
            {
                return true;
            }

            foreach (var trivia in tree.GetRoot().DescendantTrivia(descendIntoTrivia: true))
            {
                if (!trivia.IsKind(SyntaxKind.DisabledTextTrivia))
                    continue;
                var stripped = StripDirectiveLines(trivia.ToFullString());
                if (TokenStreamContainsDottedReference(
                        SyntaxFactory.ParseTokens(stripped),
                        firstSegment,
                        secondSegment,
                        dotted))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TokenStreamContainsDottedReference(
            IEnumerable<SyntaxToken> tokens,
            string firstSegment,
            string secondSegment,
            string dotted)
        {
            var stage = 0;
            foreach (var token in tokens)
            {
                if ((token.IsKind(SyntaxKind.StringLiteralToken)
                     || token.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    && token.ValueText.IndexOf(dotted, StringComparison.Ordinal) >= 0)
                {
                    return true;
                }

                if (token.IsKind(SyntaxKind.InterpolatedStringToken)
                    && token.Text.IndexOf(dotted, StringComparison.Ordinal) >= 0)
                {
                    return true;
                }

                if (stage == 0)
                {
                    stage = token.IsKind(SyntaxKind.IdentifierToken) && token.ValueText == firstSegment ? 1 : 0;
                }
                else if (stage == 1)
                {
                    if (token.IsKind(SyntaxKind.DotToken))
                        stage = 2;
                    else
                        stage = token.IsKind(SyntaxKind.IdentifierToken) && token.ValueText == firstSegment ? 1 : 0;
                }
                else
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken) && token.ValueText == secondSegment)
                        return true;
                    stage = token.IsKind(SyntaxKind.IdentifierToken) && token.ValueText == firstSegment ? 1 : 0;
                }
            }

            return false;
        }

        private static string StripDirectiveLines(string text)
        {
            var sb = new StringBuilder(text.Length);
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (!lines[i].TrimStart().StartsWith("#", StringComparison.Ordinal))
                    sb.Append(lines[i]);
                if (i < lines.Length - 1)
                    sb.Append('\n');
            }

            return sb.ToString();
        }

        private static List<string> CollectStringLiterals(SyntaxNode root)
        {
            var result = root.DescendantNodes()
                .OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToList();
            result.AddRange(root.DescendantNodes()
                .OfType<InterpolatedStringTextSyntax>()
                .Select(t => t.TextToken.ValueText));
            return result;
        }

        private static string ExtractStringLiteral(ExpressionSyntax expression)
        {
            var literal = Assert.IsType<LiteralExpressionSyntax>(expression);
            Assert.True(literal.IsKind(SyntaxKind.StringLiteralExpression));
            return literal.Token.ValueText;
        }

        private static MethodDeclarationSyntax FindDeclaredMethod(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes()
                .OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
        }

        private static VariableDeclaratorSyntax FindFieldVar(SyntaxNode root, string fieldName)
        {
            return root.DescendantNodes()
                .OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == fieldName);
        }

        private static CompilationUnitSyntax ParseSyntax(string relativePath, string[] preprocessorSymbols)
        {
            var options = CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(ResolveRepoFile(relativePath)).Replace("\r\n", "\n"), options).GetCompilationUnitRoot();
        }

        private static string ResolveRepoFile(string relativePath)
        {
            return Path.Combine(FindRepoRootDirectory(), relativePath.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string FindRepoRootDirectory()
        {
            var current = new DirectoryInfo(AppContext.BaseDirectory);
            while (current != null)
            {
                if (File.Exists(Path.Combine(current.FullName, "Packages", "dev.unity2foxglove.sdk", "package.json")))
                    return current.FullName;
                current = current.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }
    }
}
