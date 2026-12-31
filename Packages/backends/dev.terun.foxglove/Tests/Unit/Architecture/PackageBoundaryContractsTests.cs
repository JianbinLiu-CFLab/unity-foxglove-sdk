// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Architecture
// Purpose: Consolidated Architecture contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Architecture
{
    [Trait("Domain", "Architecture")]
    public sealed class PackageBoundaryContractsTests
    {
        [Fact]
        public void MirrorSinkTrackedCubeFrameBuilderTlsAndWorkerContractsHold()
        {
            var sinkRoot = ClientDispatchParse("Packages/backends/dev.terun.foxglove.gateway.win64/Runtime/RemoteGatewayMirrorSink.cs");
            ClientDispatchAssertMutableInstanceField(sinkRoot, "_disposed", "int", SyntaxKind.PrivateKeyword);
            var sinkDispose = ClientDispatchFindMethod(sinkRoot, "Dispose");
            Assert.True(ClientDispatchHasInvocation(sinkDispose, "Interlocked.CompareExchange", "ref _disposed", "1", "0"));

            var testLogRoot = ClientDispatchParse("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/TestLog.cs");
            var trackedCube = ClientDispatchAssertMutableInstanceField(testLogRoot, "_trackedCube", "Transform", SyntaxKind.PrivateKeyword);
            Assert.True(trackedCube.AttributeLists.SelectMany(a => a.Attributes)
                .Any(a => a.Name.ToString() is "SerializeField" or "SerializeFieldAttribute"));
            var awake = ClientDispatchFindMethod(testLogRoot, "Awake");
            Assert.True(awake.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "Debug.LogWarning"
                && inv.ArgumentList.Arguments.Any(arg =>
                    arg.Expression is LiteralExpressionSyntax lit
                    && lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && lit.Token.ValueText.Contains("publishing this transform instead", StringComparison.Ordinal))));

            var builderRoot = ClientDispatchParse("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraRawImageFrameBuilder.cs");
            var checkedLen = ClientDispatchFindMethod(builderRoot, "CheckedRgb24ByteLength");
            Assert.True(checkedLen.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.True(checkedLen.Modifiers.Any(m => m.IsKind(SyntaxKind.StaticKeyword)));
            Assert.Equal("int", checkedLen.ReturnType.ToString());
            Assert.True(checkedLen.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                v.Identifier.ValueText == "byteLength"
                && v.Initializer != null
                && v.Initializer.Value.ToString() == "(long)width * height * 3L"));
            Assert.True(checkedLen.DescendantNodes().OfType<IfStatementSyntax>()
                .Any(ifs => ifs.Condition.ToString() == "byteLength > int.MaxValue"));

            var workerRoot = ClientDispatchParse("Packages/backends/dev.terun.foxglove/Runtime/Utilities/BackgroundWorkerLifecycle.cs");
            var workerClass = workerRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "BackgroundWorkerLifecycle");
            Assert.True(workerClass.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword)));
            Assert.True(workerClass.Modifiers.Any(m => m.IsKind(SyntaxKind.SealedKeyword)));
            Assert.NotNull(workerClass.BaseList);
            Assert.Contains(workerClass.BaseList.Types, bt => bt.Type.ToString() == "IDisposable");
            var workerDispose = ClientDispatchFindMethod(workerClass, "Dispose");
            Assert.True(ClientDispatchHasInvocation(workerDispose, "Idle.Dispose"));

            var pipelineRoot = ClientDispatchParse("Packages/backends/dev.terun.foxglove/Runtime/Utilities/BackgroundEncodePipeline.cs");
            Assert.True(pipelineRoot.DescendantNodes().OfType<FinallyClauseSyntax>()
                .Any(fc => ClientDispatchHasInvocation(fc, "_worker.Dispose")));
        }

        /// <summary>
        /// Verifies Phase146B Lyrical Win64 runtime package metadata, asmdef constraints, README docs,
        /// selector convention, and registry wiring.
        /// </summary>
        [Fact]
        public void LyricalRuntimePackageDocsAndSelectorContractsHold()
        {
            using (var lyricalPkg = StructuredConfigContract.LoadJsonDocument(
                "Packages/ros2/runtimes/dev.terun.ros2.runtime.lyrical.win64/package.json"))
            {
                var root = lyricalPkg.RootElement;
                Assert.Equal("dev.terun.ros2.runtime.lyrical.win64", root.GetProperty("name").GetString());
                Assert.Contains("Lyrical Win64", root.GetProperty("displayName").GetString() ?? string.Empty, StringComparison.Ordinal);
                Assert.Equal("r2fu-lyrical-win64", root.GetProperty("unity2foxgloveRuntimeId").GetString());
                Assert.Empty(root.GetProperty("dependencies").EnumerateObject());
            }

            using (var lyricalAsmdef = StructuredConfigContract.LoadJsonDocument(
                "Packages/ros2/runtimes/dev.terun.ros2.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/Unity2Foxglove.Ros2ForUnity.Runtime.LyricalWin64.asmdef"))
            {
                var raw = lyricalAsmdef.RootElement.GetRawText();
                Assert.DoesNotContain("UNITY2FOXGLOVE_ROS2_FOR_UNITY", raw, StringComparison.Ordinal);
                var constraints = lyricalAsmdef.RootElement.GetProperty("defineConstraints")
                    .EnumerateArray()
                    .Select(e => e.GetString())
                    .ToArray();
                Assert.Equal(new[] { "UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN" }, constraints);
            }

            var r2fuReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/ros2/dev.terun.ros2.native/README.md");
            var r2fuLines = B4B2AllDocLines(r2fuReadme);
            B4B2AssertContainsLine(r2fuLines, "dev.terun.ros2.runtime.lyrical.win64", StringComparison.Ordinal);
            B4B2AssertContainsLine(r2fuLines, "active runtime dropdown", StringComparison.Ordinal);
            B4B2AssertContainsLine(r2fuLines, "After an Editor session has loaded one ROS2 runtime", StringComparison.Ordinal);

            var adapterSampleReadme = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/ros2/dev.terun.ros2.native/Samples~/ROS2 For Unity External Adapter/README.md");
            var adapterSampleLines = B4B2AllDocLines(adapterSampleReadme);
            B4B2AssertContainsLine(adapterSampleLines, "dev.terun.ros2.runtime.lyrical.win64", StringComparison.Ordinal);
            B4B2AssertContainsLine(adapterSampleLines, "active runtime dropdown", StringComparison.Ordinal);
            B4B2AssertContainsLine(adapterSampleLines, "If this Editor session already entered Play Mode", StringComparison.Ordinal);

            var selectorRoots = B4B2ParseWithPartials(
                "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelection.cs");
            B4B2AssertNoExactStringLiteral(selectorRoots, "Lyrical Win64");
            B4B2AssertNoEditorApplicationOpenProject(selectorRoots);

            using (var nativeAsmdef = StructuredConfigContract.LoadJsonDocument(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Unity2Foxglove.Ros2ForUnity.Native.asmdef"))
            {
                var raw = nativeAsmdef.RootElement.GetRawText();
                Assert.DoesNotContain("UNITY2FOXGLOVE_ROS2_FOR_UNITY_JAZZY_WIN64_PACKAGE", raw, StringComparison.Ordinal);
                Assert.DoesNotContain("UNITY2FOXGLOVE_ROS2_FOR_UNITY_LYRICAL_WIN64_PACKAGE", raw, StringComparison.Ordinal);
            }
        }

        [Fact]
        public void Ros2RuntimeContextProfilerSmokeAndOverlayContractsHold()
        {
            var lyricalTrees = P45McParseWithPartials(
                "Packages/ros2/runtimes/dev.terun.ros2.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs");
            var lyricalCtor = lyricalTrees.SelectMany(t => t.DescendantNodes().OfType<ConstructorDeclarationSyntax>())
                .First(c => c.Identifier.ValueText == "ROS2ForUnity");
            var winIf = lyricalCtor.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition.ToString() == "GetOS() == Platform.Windows" && s.Else != null);
            Assert.NotNull(winIf);

            var rtAsmdef = JObject.Parse(File.ReadAllText(P45McPath(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Unity2Foxglove.Ros2ForUnity.asmdef")));
            var edAsmdef = JObject.Parse(File.ReadAllText(P45McPath(
                "Packages/ros2/dev.terun.ros2.native/Editor/Unity2Foxglove.Ros2ForUnity.Editor.asmdef")));
            Assert.Equal(true, (bool?)rtAsmdef["autoReferenced"]);
            Assert.Equal(true, (bool?)edAsmdef["autoReferenced"]);
            var r2fuReadmeLines = File.ReadLines(P45McPath("Packages/ros2/dev.terun.ros2.native/README.md")).ToList();
            Assert.Contains(r2fuReadmeLines, l => l.IndexOf("autoReferenced=true", StringComparison.Ordinal) >= 0);
            Assert.Contains(r2fuReadmeLines, l => l.IndexOf("predefined project assemblies", StringComparison.Ordinal) >= 0);

            var r2fuCtx = CSharpSyntaxTree.ParseText(
                File.ReadAllText(P45McPath(
                    "Packages/ros2/dev.terun.ros2.native/Samples~/ROS2 For Unity External Adapter/Ros2ForUnityExternalContext.cs")),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN")).GetCompilationUnitRoot();
            foreach (var propName in new[] { "IsAvailable", "Status", "StatusMessage" })
            {
                var statusProp = r2fuCtx.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                    .Single(p => p.Identifier.ValueText == propName);
                Assert.DoesNotContain(
                    statusProp.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    i => i.Expression.ToString() == "TryEnsureReady"
                         || i.Expression.ToString().EndsWith("AddComponent<ROS2UnityComponent>", StringComparison.Ordinal));
            }

            var pc2Builder = P45McParse(
                "Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Builders/Ros2CdrSensorPointCloud2Builder.cs");
            var serializeMethods = pc2Builder.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(m => m.Identifier.ValueText == "Serialize" || m.Identifier.ValueText == "SerializeOwned")
                .ToList();
            Assert.Contains(serializeMethods, m => m.Identifier.ValueText == "Serialize" && m.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.True(serializeMethods.Count >= 4);
            Assert.All(serializeMethods, m =>
                Assert.DoesNotContain(
                    m.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    i => i.Expression.ToString().EndsWith("EnsureLittleEndianRuntime", StringComparison.Ordinal)));

            var pcEditor = CSharpSyntaxTree.ParseText(
                File.ReadAllText(P45McPath("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs")),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_EDITOR")).GetCompilationUnitRoot();
            var onEnable = pcEditor.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "OnEnable");
            var allFindProps = pcEditor.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "serializedObject.FindProperty");
            var onEnableFindProps = onEnable.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression.ToString() == "serializedObject.FindProperty");
            Assert.True(allFindProps > 0 && allFindProps == onEnableFindProps);

            var overlay = P45McParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveDebugOverlay.cs");
            Assert.Contains(
                overlay.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString().EndsWith("PublishJson", StringComparison.Ordinal)
                    && i.ArgumentList.Arguments.Count == 4
                    && i.ArgumentList.Arguments[0].Expression.ToString() == "topic"
                    && i.ArgumentList.Arguments[1].Expression.ToString() == "\"\""
                    && i.ArgumentList.Arguments[2].Expression.ToString() == "envelope"
                    && i.ArgumentList.Arguments[3].Expression.ToString() == "timestamp");

            var mgrSetup = P45McParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Setup.cs");
            var pubSidecar = mgrSetup.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "PublishPendingRecordingSidecar");
            Assert.True(pubSidecar.Modifiers.Any(SyntaxKind.PrivateKeyword) && pubSidecar.ReturnType.ToString() == "bool");

            var smoke = CSharpSyntaxTree.ParseText(
                File.ReadAllText(P45McPath("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs")),
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY_EDITOR", "UNITY2FOXGLOVE_ROS2_FOR_UNITY", "UNITY_EDITOR_WIN")).GetCompilationUnitRoot();
            var batchRunner = smoke.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "BatchRunner");
            Assert.Contains(
                batchRunner.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "EnsureExecutorStarted");
        }

        [Fact]
        public void GeneratedProtoAsmdefMetaAndEditorContractsHold()
        {
            using (var protoAsmdef = JsonDocument.Parse(PkgMetaDefineReadText("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Unity.FoxgloveSDK.Proto.asmdef")))
            {
                var refs = protoAsmdef.RootElement.GetProperty("references").EnumerateArray().Select(r => r.GetString()).ToArray();
                Assert.Contains("Unity.FoxgloveSDK", refs);
                Assert.Contains("Unity.FoxgloveSDK.Proto.Generated", refs);
            }

            var ros2GenRoot = PkgMetaDefineParse("Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2CdrGeneratedDeserializers.g.cs");
            Assert.True(ros2GenRoot.DescendantNodes().OfType<AliasQualifiedNameSyntax>()
                .Any(a => a.Alias.Identifier.ValueText == "global"
                    && a.Name.Identifier.ValueText == "Foxglove"
                    && a.Parent is QualifiedNameSyntax));

            foreach (var metaRel in new[]
                     {
                         "Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Generated/McapRos2CdrTypedDecoderFactory.cs.meta",
                         "Packages/ros2/dev.terun.ros2.bridge/Runtime/Schemas/Ros2Msg/Generated/Ros2BridgePublisher.cs.meta"
                     })
            {
                var lines = PkgMetaDefineReadText(metaRel).Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                Assert.True(lines.Any(l => string.Equals(l, "MonoImporter:", StringComparison.Ordinal)));
            }

            var managerRoot = PkgMetaDefineParse("Packages/backends/dev.terun.foxglove/Editor/Manager/FoxgloveManagerEditor.cs");
            var onDisable = PkgMetaDefineFindMethod(managerRoot, "OnDisable");
            Assert.True(onDisable.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_mcapReplayPreflight.Dispose"
                    && inv.ArgumentList.Arguments.Count == 0));

            using (var editorAsmdef = JsonDocument.Parse(PkgMetaDefineReadText("Packages/backends/dev.terun.foxglove/Editor/Unity.FoxgloveSDK.Editor.asmdef")))
            {
                var refs = editorAsmdef.RootElement.GetProperty("references").EnumerateArray().Select(r => r.GetString()).ToArray();
                Assert.Contains("Unity.FoxgloveSDK.Proto.Generated", refs);
            }

            var camEditorRoot = PkgMetaDefineParse("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxgloveCameraPublisherEditor.cs");
            Assert.True(camEditorRoot.DescendantNodes().OfType<LiteralExpressionSyntax>().Any(lit =>
                lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == "Provider Payload"));
        }

        /// <summary>
        /// Verifies Phase 161 Jazzy package metadata, asmdef, inventory, adoption manifest, and Phase 145 SystemInfo contracts.
        /// </summary>
        [Fact]
        public void JazzyPackageAndSystemInfoContractsHold()
        {
            using (var pkgDoc = StructuredConfigContract.LoadJsonDocument(JazzyPackageJsonPath))
            {
                var root = pkgDoc.RootElement;
                Assert.Equal("dev.terun.ros2.runtime.jazzy.win64", root.GetProperty("name").GetString());
                Assert.Contains("Jazzy Win64", root.GetProperty("displayName").GetString() ?? string.Empty, StringComparison.Ordinal);
                Assert.Equal("r2fu-jazzy-win64", root.GetProperty("unity2foxgloveRuntimeId").GetString());
            }

            using (var asmdefDoc = StructuredConfigContract.LoadJsonDocument(JazzyAsmdefPath))
            {
                B1dJsAssertJsonDoesNotContain(asmdefDoc.RootElement, "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            }

            using (var invDoc = StructuredConfigContract.LoadJsonDocument(JazzyInventoryPath))
            {
                foreach (var stalePath in new[]
                {
                    "test_msgs_complex_nested_key__rosidl_typesupport_c_native.dll",
                    "test_msgs_keyed_long__rosidl_typesupport_c_native.dll",
                    "test_msgs_keyed_string__rosidl_typesupport_c_native.dll",
                    "test_msgs_non_keyed_with_nested_key__rosidl_typesupport_c_native.dll",
                })
                {
                    B1dJsAssertJsonDoesNotContain(invDoc.RootElement, stalePath);
                }
            }

            using (var adoptionDoc = StructuredConfigContract.LoadJsonDocument(AdoptionManifestPath))
            {
                B1dJsAssertJsonDoesNotContain(
                    adoptionDoc.RootElement,
                    "709c7c5ecb693402ab0d3dbb3ec0268e1b7a6db0e18cb694e922278e10cbcb7a");
            }

            var sysInfoRoots = B1dJsParseAcrossProfiles(SystemInfoPublisherPath);
            foreach (var root in sysInfoRoots)
            {
                Assert.Empty(root.DescendantTokens()
                    .Where(t => t.IsKind(SyntaxKind.IdentifierToken) || t.IsKind(SyntaxKind.StringLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken))
                    .Where(t => t.ValueText.Contains("SupportsRos2Encoding", StringComparison.Ordinal)
                                || t.ValueText.Contains("Ros2", StringComparison.Ordinal)
                                || t.ValueText.Contains("ROS2", StringComparison.Ordinal)
                                || t.ValueText.Contains("foxglove.Log", StringComparison.Ordinal)));
            }
        }

        /// <summary>
        /// Verifies Jazzy scalable time-source locking, PointCloud worker diagnostic scratch reuse,
        /// RemoteGatewayPackageShapeTests assertions, TriggerEmitter read-only list parameters,
        /// FoxgloveStatusSmoke disable cleanup, and runtime package validator call sites.
        /// </summary>
        [Fact]
        public void TimeSourceDiagnosticsEmitterAndValidatorsContractsHold()
        {
            var jazzyTime = ParseTree(
                "Packages/ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Time/ROS2ScalableTimeSource.cs");
            VerifyPrivateReadOnlyObjectField(jazzyTime, "mutex");
            VerifyPrivateReadOnlyObjectField(jazzyTime, "clockMutex");
            Assert.Contains(jazzyTime.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables),
                v => v.Identifier.ValueText == "timeScaleChangeLogged"
                    && Assert.IsType<FieldDeclarationSyntax>(v.Parent.Parent).Declaration.Type.ToString() == "bool"
                    && Assert.IsType<FieldDeclarationSyntax>(v.Parent.Parent).Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.Contains(jazzyTime.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => SyntaxFactory.AreEquivalent(m, SyntaxFactory.ParseExpression("Thread.CurrentThread.ManagedThreadId")));
            var lockExprs = jazzyTime.DescendantNodes().OfType<LockStatementSyntax>()
                .Select(l => l.Expression.ToString())
                .ToArray();
            Assert.Contains("mutex", lockExprs);
            Assert.Contains("clockMutex", lockExprs);

            var pcDiag = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/FoxglovePointCloudPublisher.Diagnostics.cs");
            var scratchField = pcDiag.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Single(v => v.Identifier.ValueText == "_packedPointCloudWorkerTimingArgs");
            var scratchDecl = Assert.IsType<FieldDeclarationSyntax>(scratchField.Parent.Parent);
            Assert.Equal("object[]", scratchDecl.Declaration.Type.ToString());
            Assert.Contains(scratchDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(scratchDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.NotNull(scratchField.Initializer);
            Assert.True(SyntaxFactory.AreEquivalent(
                scratchField.Initializer.Value,
                SyntaxFactory.ParseExpression("new object[24]")));
            var logTiming = FindMethod(pcDiag, "LogPackedPointCloudWorkerTiming");
            Assert.Contains(logTiming.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "args"
                    && v.Initializer?.Value.ToString() == "_packedPointCloudWorkerTimingArgs");

            var rgShape = ParseTree("Packages/backends/dev.terun.foxglove/Tests/Unit/Architecture/RemoteGatewayPackageShapeTests.cs");
            Assert.Contains(rgShape.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Assert.Matches"
                    && i.ArgumentList.Arguments.Count >= 1
                    && i.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                    && lit.Token.ValueText == "^[0-9a-f]{64}$");
            var findRepoRoot = FindMethod(rgShape, "FindRepoRoot");
            Assert.Contains(findRepoRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "File.Exists"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].Expression is InvocationExpressionSyntax combine
                    && combine.Expression.ToString() == "Path.Combine"
                    && combine.ArgumentList.Arguments.Count == 5
                    && combine.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax p1
                    && p1.Token.ValueText == "Packages"
                    && combine.ArgumentList.Arguments[3].Expression is LiteralExpressionSyntax p2
                    && p2.Token.ValueText == "dev.terun.foxglove"
                    && combine.ArgumentList.Arguments[4].Expression is LiteralExpressionSyntax p3
                    && p3.Token.ValueText == "package.json");

            var emitter = ParseTree("Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/TriggerEmitter.cs");
            var emitApply = FindMethod(emitter, "EmitApplyMethods");
            var parms = emitApply.ParameterList.Parameters
                .Select(p => (Type: p.Type?.ToString(), Name: p.Identifier.ValueText))
                .ToArray();
            Assert.Contains(("IReadOnlyList<ApplyMember>", "applyMembers"), parms);
            Assert.Contains(("IReadOnlyList<FoxgloveSourceEmitter.TopicMember>", "legacyWebSocketInputMembers"), parms);
            Assert.Contains(("IReadOnlyList<FoxgloveSourceEmitter.TopicMember>", "transactionalInputMembers"), parms);

            var smoke = ParseTree("Unity2Foxglove/Assets/Scripts/ManualAcceptance/FoxgloveStatusSmoke.cs");
            var onDisable = FindMethod(smoke, "OnDisable");
            Assert.Contains(onDisable.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(onDisable.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "StopAutoClearRoutine" && i.ArgumentList.Arguments.Count == 0);
            var stopRoutine = FindMethod(smoke, "StopAutoClearRoutine");
            Assert.Contains(stopRoutine.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "autoClearRoutine"
                    && a.Right.IsKind(SyntaxKind.NullLiteralExpression));

            const string pyProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])

def parse(rel):
    return ast.parse((repo / rel).read_text(encoding='utf-8'))

def is_call(node, name):
    return isinstance(node, ast.Call) and ast.unparse(node.func) == name

def const_str(node):
    return node.value if isinstance(node, ast.Constant) and isinstance(node.value, str) else None

lv = parse('Scripts/ros2forunity/windows/lyrical/validate_r2fu_runtime_package/implementation_lyrical.py')
assert any(
    is_call(n, 'check_ros2cs_metadata_descriptions')
    and len(n.args) == 1 and isinstance(n.args[0], ast.Name) and n.args[0].id == 'results'
    for n in ast.walk(lv)
)

lb = parse('Scripts/ros2forunity/windows/lyrical/Decomposed/build_r2fu_runtime_package/04_build_pipeline.py')
assert any(
    is_call(n, 'validate_ros2cs_metadata_descriptions')
    and len(n.args) == 1 and ast.unparse(n.args[0]) == 'paths.package'
    for n in ast.walk(lb)
)

jv = parse('Scripts/ros2forunity/windows/jazzy/validate_r2fu_runtime_package/sections/checks_runtime.py')
labels = {
    const_str(n.args[1])
    for n in ast.walk(jv)
    if is_call(n, 'add') and len(n.args) >= 2 and isinstance(n.args[0], ast.Name) and n.args[0].id == 'results'
}
assert 'ROS2ScalableTimeSource locks Unity time snapshot state' in labels
assert 'ROS2ScalableTimeSource locks lazy ROS clock creation' in labels
print('OK')
";
            var repoRoot = Path.GetDirectoryName(ResolveFile("README.md"));
            var (exitCode, stdout, stderr) = RunPythonProbe(pyProbe, repoRoot);
            Assert.True(exitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"Runtime validator Python AST probe failed (exit={exitCode}): stdout={stdout} stderr={stderr}");
        }

        /// <summary>
        /// Verifies Phase 173-103, 173-104, 173-105, 173-106, and 173-107 negative C#, JSON,
        /// and structured Markdown contracts.
        /// </summary>
        [Fact]
        public void PackageBoundaryContractsHold()
        {
            var mirrorRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime/RemoteGatewayMirrorSink.cs");
            foreach (var root in mirrorRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(field =>
                        string.Equals(field.Declaration.Type.ToString(), "bool", StringComparison.Ordinal)
                        && field.Declaration.Variables.Any(v =>
                            string.Equals(v.Identifier.ValueText, "_disposed", StringComparison.Ordinal))),
                    "RemoteGatewayMirrorSink must use atomic int dispose state rather than a bool _disposed field.");
            }

            var timingRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Schemas/Proto/Publishers/CameraReadbackTiming.cs");
            foreach (var root in timingRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(binary =>
                        binary.IsKind(SyntaxKind.ModuloExpression)
                        && binary.Left is PostfixUnaryExpressionSyntax post
                        && post.IsKind(SyntaxKind.PostIncrementExpression)
                        && string.Equals(post.Operand.ToString(), "_nextSlot", StringComparison.Ordinal)),
                    "CameraReadbackTiming must not use unbounded _nextSlot++ % length arithmetic.");
            }

            var basicVizDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Documentation~/en/05_Verifying_Basic_Visualization.md");
            Assert.True(basicVizDoc.HasInlineCodeToken("ws://127.0.0.1:<configured port>"),
                "Basic visualization docs must document ws://127.0.0.1:<configured port>.");
            Assert.True(basicVizDoc.HasInlineCodeToken("8765"),
                "Basic visualization docs must document default port 8765.");
            Assert.True(
                basicVizDoc.ProseLines.Any(line =>
                    line.IndexOf("The default port is `8765`.", StringComparison.Ordinal) >= 0),
                "Basic visualization docs must state 'The default port is `8765`.'.");

            var cameraBindingRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityCameraBindingBase.cs");
            foreach (var root in cameraBindingRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<CatchClauseSyntax>().Any(clause =>
                        clause.Block.Statements.Count == 0),
                    "Ros2ForUnityCameraBindingBase must not swallow exceptions in empty catch blocks.");
            }

            var zhWssDoc = MarkdownContractDocument.LoadRepositoryFile(
                "Packages/backends/dev.terun.foxglove/Documentation~/zh/15_Secure_WSS.md");
            var tokenSection = zhWssDoc.GetSectionLines("6. Shared Token 限制");
            Assert.NotEmpty(tokenSection);
            foreach (var surface in new[] { "浏览器历史", "代理日志", "客户端诊断信息" })
            {
                Assert.True(
                    tokenSection.Any(line => line.IndexOf(surface, StringComparison.Ordinal) >= 0),
                    "zh/15_Secure_WSS.md must list token leak surface: " + surface);
            }

            var replayAdapterTestRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Tests/Unit/Replay/ReplayObjectAdapterProtobufTests.cs");
            RoslynNegativeContractAssert.AssertNoTypeReference(replayAdapterTestRoots, "DirectoryNotFoundException");
            RoslynNegativeContractAssert.AssertNoMemberAccess(
                replayAdapterTestRoots,
                "BaseDirectory",
                node => node is MemberAccessExpressionSyntax m
                    && string.Equals(m.Expression.ToString(), "AppContext", StringComparison.Ordinal));

            var sharedClockRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveSharedSensorClock.cs");
            foreach (var root in sharedClockRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<CheckedExpressionSyntax>().Any(checkedExpr =>
                        checkedExpr.DescendantNodes().OfType<IdentifierNameSyntax>()
                            .Any(id => string.Equals(id.Identifier.ValueText, "_epochUnixNs", StringComparison.Ordinal))
                        && checkedExpr.DescendantNodes().OfType<InvocationExpressionSyntax>()
                            .Any(inv => inv.Expression is MemberAccessExpressionSyntax ma
                                && string.Equals(ma.Name.Identifier.ValueText, "Round", StringComparison.Ordinal))),
                    "FoxgloveSharedSensorClock must guard double-to-ulong overflow instead of checked(_epochUnixNs + (ulong)Math.Round(...)).");
            }

            var transportProviderRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/TerunRos2TransportProvider.cs");
            foreach (var root in transportProviderRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(field =>
                        field.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                        && string.Equals(field.Declaration.Type.ToString(), "FoxgloveManager", StringComparison.Ordinal)),
                    "TerunRos2TransportProvider must not declare a static FoxgloveManager field.");
                Assert.False(
                    root.DescendantNodes().OfType<PropertyDeclarationSyntax>().Any(prop =>
                        prop.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword))
                        && string.Equals(prop.Type.ToString(), "FoxgloveManager", StringComparison.Ordinal)),
                    "TerunRos2TransportProvider must not declare a static FoxgloveManager property.");
            }

            using (var gatewayArtifact = StructuredConfigContract.LoadJsonDocument(
                "Packages/backends/dev.terun.foxglove.gateway.win64/Runtime/Plugins/Windows/x86_64/foxglove-gateway-native-artifact.json"))
            {
                U3WfAssertNoJsonStringMatches(
                    gatewayArtifact.RootElement,
                    val => val.IndexOf("u2fg171target", StringComparison.OrdinalIgnoreCase) >= 0,
                    "Remote gateway artifact metadata must not commit local Cargo target paths.");
            }

            var samplePointCloudRoots = RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(
                "Packages/ros2/dev.terun.ros2.bridge/Samples~/Ros2BridgeSample/Scripts/Ros2BridgeSamplePointCloud.cs");
            foreach (var root in samplePointCloudRoots)
            {
                Assert.False(
                    root.DescendantNodes().OfType<BinaryExpressionSyntax>().Any(binary =>
                        binary.IsKind(SyntaxKind.EqualsExpression)
                        && ((string.Equals(binary.Left.ToString(), "_points", StringComparison.Ordinal)
                                && binary.Right.IsKind(SyntaxKind.NullLiteralExpression))
                            || (binary.Left.IsKind(SyntaxKind.NullLiteralExpression)
                                && string.Equals(binary.Right.ToString(), "_points", StringComparison.Ordinal)))),
                    "Ros2BridgeSamplePointCloud must not branch on _points == null.");
            }
        }

        private static readonly string ClientDispatchRepoRoot = ClientDispatchFindRepoRoot();

        private static FieldDeclarationSyntax ClientDispatchAssertMutableInstanceField(
            SyntaxNode root, string fieldName, string typeName, SyntaxKind accessKind)
        {
            var field = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == fieldName));
            Assert.True(field.Modifiers.Any(m => m.IsKind(accessKind)));
            Assert.DoesNotContain(field.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword)
                || m.IsKind(SyntaxKind.ReadOnlyKeyword)
                || m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal(typeName, field.Declaration.Type.ToString());
            return field;
        }

        private static MethodDeclarationSyntax ClientDispatchFindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static bool ClientDispatchHasInvocation(SyntaxNode scope, string target, params string[] expectedArgs)
            => scope.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == target
                && inv.ArgumentList.Arguments.Count == expectedArgs.Length
                && expectedArgs.Select((e, i) => inv.ArgumentList.Arguments[i].ToString() == e).All(x => x));

        private static SyntaxNode ClientDispatchParse(string relativePath)
        {
            var full = Path.Combine(ClientDispatchRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetRoot();
        }

        private static string ClientDispatchFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || File.Exists(Path.Combine(dir.FullName, ".git"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

        private static void B4B2AssertNoEditorApplicationOpenProject(IReadOnlyList<CompilationUnitSyntax> roots)
        {
            foreach (var root in roots)
            {
                var staticUsing = root.DescendantNodes()
                    .OfType<UsingDirectiveSyntax>()
                    .FirstOrDefault(u => u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword)
                                         && B4B2IsTypeReceiver(u.Name, "EditorApplication"));
                Assert.Null(staticUsing);
            }

            RoslynNegativeContractAssert.AssertNoMemberAccess(roots, "OpenProject",
                node => node is MemberAccessExpressionSyntax ma
                        && B4B2IsTypeReceiver(ma.Expression, "EditorApplication"));
        }

        private static bool B4B2IsTypeReceiver(ExpressionSyntax expr, string simpleTypeName)
        {
            while (expr is ParenthesizedExpressionSyntax paren)
                expr = paren.Expression;

            string terminal = null;
            if (expr is IdentifierNameSyntax id)
                terminal = id.Identifier.ValueText;
            else if (expr is GenericNameSyntax gen)
                terminal = gen.Identifier.ValueText;
            else if (expr is MemberAccessExpressionSyntax ma)
                terminal = ma.Name.Identifier.ValueText;
            else if (expr is AliasQualifiedNameSyntax aq)
                terminal = aq.Name.Identifier.ValueText;
            else if (expr is QualifiedNameSyntax qn)
                terminal = qn.Right.Identifier.ValueText;

            return string.Equals(terminal, simpleTypeName, StringComparison.Ordinal);
        }

        private static IReadOnlyList<CompilationUnitSyntax> B4B2ParseWithPartials(string primaryRelativePath)
        {
            var rootDir = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var primaryFull = RoslynNegativeContractAssert.ResolveRepositoryFile(primaryRelativePath);
            var files = new List<string> { primaryRelativePath };
            var dir = Path.GetDirectoryName(primaryFull);
            var stem = Path.GetFileNameWithoutExtension(primaryFull);
            if (!string.IsNullOrEmpty(dir))
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly)
                    .OrderBy(p => p, StringComparer.Ordinal))
                {
                    var rel = Path.GetRelativePath(rootDir, sibling).Replace('\\', '/');
                    if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                        files.Add(rel);
                }

                var decomposedDir = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposedDir))
                {
                    foreach (var part in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                        .OrderBy(p => p, StringComparer.Ordinal))
                    {
                        var rel = Path.GetRelativePath(rootDir, part).Replace('\\', '/');
                        if (!files.Contains(rel, StringComparer.OrdinalIgnoreCase))
                            files.Add(rel);
                    }
                }
            }

            var roots = new List<CompilationUnitSyntax>();
            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            return roots;
        }

        private static void B4B2AssertNoExactStringLiteral(
            IReadOnlyList<CompilationUnitSyntax> roots,
            string exactValue)
        {
            foreach (var root in roots)
            {
                var hit = root.DescendantNodes()
                    .OfType<LiteralExpressionSyntax>()
                    .FirstOrDefault(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                                         && string.Equals(l.Token.ValueText, exactValue, StringComparison.Ordinal));
                Assert.Null(hit);
            }
        }

        private static IReadOnlyList<string> B4B2AllDocLines(MarkdownContractDocument doc)
        {
            var all = new List<string>(doc.ProseLines.Count + doc.CodeBlocks.Sum(b => b.Lines.Count));
            all.AddRange(doc.ProseLines);
            foreach (var block in doc.CodeBlocks)
                all.AddRange(block.Lines);
            return all;
        }

        private static void B4B2AssertContainsLine(
            IReadOnlyList<string> lines,
            string expectedFragment,
            StringComparison comparison)
        {
            Assert.Contains(lines, l => l.IndexOf(expectedFragment, comparison) >= 0);
        }

        private static readonly string P45McRepoRoot = P45McFindRepoRoot();

        private static string P45McPath(string relativePath)
            => Path.Combine(P45McRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));

        private static CompilationUnitSyntax P45McParse(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P45McPath(relativePath))).GetCompilationUnitRoot();

        private static List<CompilationUnitSyntax> P45McParseWithPartials(string relativePath)
        {
            var full = P45McPath(relativePath);
            var list = new List<CompilationUnitSyntax>
            {
                CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetCompilationUnitRoot()
            };
            var dir = Path.GetDirectoryName(full);
            var stem = Path.GetFileNameWithoutExtension(full);
            if (dir != null)
            {
                foreach (var sibling in Directory.GetFiles(dir, stem + ".*.cs", SearchOption.TopDirectoryOnly).OrderBy(p => p, StringComparer.Ordinal))
                    list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(sibling)).GetCompilationUnitRoot());
                var decomposed = Path.Combine(dir, "Decomposed", stem);
                if (Directory.Exists(decomposed))
                {
                    foreach (var part in Directory.GetFiles(decomposed, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
                        list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(part)).GetCompilationUnitRoot());
                }
            }
            return list;
        }

        private static string P45McFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Packages", "backends", "dev.terun.foxglove", "package.json")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root.");
        }

        private static readonly string PkgMetaDefineRepoRoot = PkgMetaDefineFindRepoRoot();

        private static MethodDeclarationSyntax PkgMetaDefineFindMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static SyntaxNode PkgMetaDefineParse(string relativePath, params string[] preprocessorSymbols)
        {
            var options = preprocessorSymbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(PkgMetaDefineReadText(relativePath), options).GetRoot();
        }

        private static string PkgMetaDefineReadText(string relativePath)
        {
            var full = Path.Combine(PkgMetaDefineRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            return File.ReadAllText(full);
        }

        private static string PkgMetaDefineFindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || File.Exists(Path.Combine(dir.FullName, ".git"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repository root from " + AppContext.BaseDirectory);
        }

        private const string JazzyPackageJsonPath = "Packages/ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64/package.json";

        private const string JazzyAsmdefPath = "Packages/ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Unity2Foxglove.Ros2ForUnity.Runtime.JazzyWin64.asmdef";

        private const string JazzyInventoryPath = "Packages/ros2/runtimes/dev.terun.ros2.runtime.jazzy.win64/RuntimeSupport/r2fu-jazzy-win64-runtime-inventory.json";

        private const string AdoptionManifestPath = "Packages/ros2/dev.terun.ros2.native/Compliance/ros2-for-unity-adoption-manifest.json";

        private const string SystemInfoPublisherPath = "Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/FoxgloveSystemInfoPublisher.cs";

        private static void B1dJsAssertJsonDoesNotContain(JsonElement element, string forbidden)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        Assert.DoesNotContain(forbidden, prop.Name, StringComparison.Ordinal);
                        B1dJsAssertJsonDoesNotContain(prop.Value, forbidden);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        B1dJsAssertJsonDoesNotContain(item, forbidden);
                    break;
                case JsonValueKind.String:
                    Assert.DoesNotContain(forbidden, element.GetString() ?? string.Empty, StringComparison.Ordinal);
                    break;
            }
        }

        private static IReadOnlyList<CompilationUnitSyntax> B1dJsParseAcrossProfiles(string relativePath)
        {
            var roots = new List<CompilationUnitSyntax>();
            var repoRoot = RoslynNegativeContractAssert.LocateRepositoryRoot();
            var files = new List<string> { relativePath };
            var fullPath = RoslynNegativeContractAssert.ResolveRepositoryFile(relativePath);
            var decomposedDir = Path.Combine(Path.GetDirectoryName(fullPath), "Decomposed", Path.GetFileNameWithoutExtension(fullPath));
            if (Directory.Exists(decomposedDir))
            {
                foreach (var child in Directory.GetFiles(decomposedDir, "*.cs", SearchOption.AllDirectories)
                             .OrderBy(p => p, StringComparer.Ordinal))
                {
                    files.Add(Path.GetRelativePath(repoRoot, child).Replace('\\', '/'));
                }
            }

            foreach (var file in files)
                roots.AddRange(RoslynNegativeContractAssert.ParseRepositoryFileAcrossProfiles(file));
            Assert.NotEmpty(roots);
            return roots;
        }

        private static void VerifyPrivateReadOnlyObjectField(SyntaxNode root, string name)
        {
            var variable = root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Single(v => v.Identifier.ValueText == name);
            var decl = Assert.IsType<FieldDeclarationSyntax>(variable.Parent.Parent);
            Assert.Equal("object", decl.Declaration.Type.ToString());
            Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.NotNull(variable.Initializer);
            Assert.True(SyntaxFactory.AreEquivalent(
                variable.Initializer.Value,
                SyntaxFactory.ParseExpression("new object()")));
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath, params string[] preprocessorSymbols)
        {
            var text = File.ReadAllText(ResolveFile(relativePath));
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(text, options).GetCompilationUnitRoot();
        }

        private static (int ExitCode, string Stdout, string Stderr) RunPythonProbe(string script, string repoRoot)
        {
            var python = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "python" : "python3";
            var psi = new ProcessStartInfo(python)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-I");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(script);
            psi.ArgumentList.Add(repoRoot);
            using var proc = Process.Start(psi);
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();
            return (proc.ExitCode, stdout, stderr);
        }

        private static string ResolveFile(string relativePath)
        {
            var explicitRoot = Environment.GetEnvironmentVariable("UNITY2FOXGLOVE_REPO_ROOT");
            var dir = !string.IsNullOrWhiteSpace(explicitRoot)
                ? new DirectoryInfo(Path.GetFullPath(explicitRoot))
                : new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Unity2Foxglove.sln"))
                    || Directory.Exists(Path.Combine(dir.FullName, ".git"))
                    || File.Exists(Path.Combine(dir.FullName, ".git")))
                {
                    return Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root for " + relativePath);
        }

        private static void U3WfAssertNoJsonStringMatches(
            JsonElement element,
            Func<string, bool> forbiddenPredicate,
            string failureMessage)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.String:
                    Assert.False(forbiddenPredicate(element.GetString() ?? string.Empty), failureMessage);
                    break;
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        Assert.False(forbiddenPredicate(prop.Name), failureMessage);
                        U3WfAssertNoJsonStringMatches(prop.Value, forbiddenPredicate, failureMessage);
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray())
                        U3WfAssertNoJsonStringMatches(item, forbiddenPredicate, failureMessage);
                    break;
            }
        }
    }
}
