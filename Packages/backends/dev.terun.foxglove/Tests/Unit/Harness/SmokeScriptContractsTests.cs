// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Consolidated Harness contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using System;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class SmokeScriptContractsTests
    {
        /// <summary>
        /// Verifies the unity-cursor-bridge TypeScript extension, Python acceptance smoke helper,
        /// runtime/manager/endpoint Roslyn AST contracts, tsconfig/package.json contracts, and test wiring.
        /// </summary>
        [Fact]
        public void ReplayCursorExtensionEndpointAndSmokeContractsHold()
        {
            var (extTokens, extStrings) = P46ExtLexTsBundle(
                "Tools/foxglove-extensions/unity-cursor-bridge/src/index.ts",
                "Tools/foxglove-extensions/unity-cursor-bridge/src/panel.ts",
                "Tools/foxglove-extensions/unity-cursor-bridge/src/panel_dom.ts",
                "Tools/foxglove-extensions/unity-cursor-bridge/src/helpers.ts");

            Assert.True(P46ExtHasSeq(extTokens, "context", ".", "watch", "(", "\"currentTime\"", ")"));
            Assert.True(P46ExtHasSeq(extTokens, "renderState", ".", "currentTime"));
            Assert.True(P46ExtHasSeq(extTokens, "context", ".", "watch", "(", "\"startTime\"", ")"));
            Assert.True(P46ExtHasSeq(extTokens, "context", ".", "watch", "(", "\"endTime\"", ")"));
            Assert.True(P46ExtHasSeq(extTokens, "context", ".", "watch", "(", "\"didSeek\"", ")"));
            Assert.True(P46ExtHasSeq(extTokens, "sec", ":", "currentTime", ".", "sec"));
            Assert.True(P46ExtHasSeq(extTokens, "nsec", ":", "currentTime", ".", "nsec"));
            Assert.True(P46ExtHasSeq(extTokens, "renderState", ".", "didSeek", "===", "true", "?", "\"seek\"", ":", "\"advance\""));
            Assert.True(P46ExtHasSeq(extTokens, "fetch", "(", "endpoint"));
            Assert.True(P46ExtHasSeq(extTokens, "enabled", ":", "true"));
            Assert.True(P46ExtHasSeq(extTokens, "name", ":", "\"Unity Replay Sync\""));
            Assert.True(P46ExtHasSeq(extTokens, "followUnity", ":", "false"));
            Assert.Contains("seekPlayback", extTokens);
            Assert.Contains(extStrings, s => P46ExtHasSubstring(s, "Replay time (UTC)"));
            Assert.Contains(extStrings, s => P46ExtHasSubstring(s, "Unity is following Foxglove"));
            Assert.Contains(extStrings, s => P46ExtHasSubstring(s, "Unity rejected replay time"));
            Assert.Contains(extStrings, s => P46ExtHasSubstring(s, "Sync Foxglove timeline to Unity"));
            Assert.Contains(extStrings, s => P46ExtHasSubstring(s, "Follow Unity replay"));

            const string smokeAstProbe = @"
import ast, pathlib, sys
repo = pathlib.Path(sys.argv[1])
tree = ast.parse((repo / 'Scripts/smoke/replay/phase139d_unity_cursor_bridge_acceptance.py').read_text(encoding='utf-8'))
doc = ast.get_docstring(tree) or ''
assert '/v1/data' in doc and 'not playhead-control evidence' in doc
fns = {n.name: n for n in tree.body if isinstance(n, ast.FunctionDef)}
assert 'parse_args' in fns and 'validate_extension_metadata' in fns and 'build_cursor_payload' in fns
parse_strs = [n.value for n in ast.walk(fns['parse_args']) if isinstance(n, ast.Constant) and isinstance(n.value, str)]
assert 'extension-metadata' in parse_strs and 'endpoint-loopback' in parse_strs
meta_strs = [n.value for n in ast.walk(fns['validate_extension_metadata']) if isinstance(n, ast.Constant) and isinstance(n.value, str)]
assert 'context.watch(""currentTime"")' in meta_strs and 'renderState.currentTime' in meta_strs
payload_strs = [n.value for n in ast.walk(fns['build_cursor_payload']) if isinstance(n, ast.Constant) and isinstance(n.value, str)]
assert 'sec' in payload_strs and 'nsec' in payload_strs
print('OK')
";
            P46ExtAssertPythonProbe(smokeAstProbe, "phase139d_unity_cursor_bridge_acceptance.py AST contract");

            var runtimeRoots = P46ExtParseWithPartials("Packages/backends/dev.terun.foxglove/Runtime/Core/Runtime/FoxgloveRuntime.cs");
            Assert.Contains(runtimeRoots.SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>()),
                f => f.Declaration.Type.ToString() == "ExternalReplayCursorController");
            Assert.Contains(runtimeRoots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>()),
                m => m.Identifier.ValueText == "GetPlaybackState");

            var managerRoots = P46ExtParseWithPartials("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs");
            var cursorField = managerRoots.SelectMany(r => r.DescendantNodes().OfType<FieldDeclarationSyntax>())
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_enableReplayCursorBridge"));
            Assert.Equal("bool", cursorField.Declaration.Type.ToString());
            var cursorVar = cursorField.Declaration.Variables.Single(v => v.Identifier.ValueText == "_enableReplayCursorBridge");
            Assert.True(cursorVar.Initializer == null || cursorVar.Initializer.Value.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(managerRoots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>()),
                m => m.Identifier.ValueText == "RefreshReplayCursorEndpointIfNeeded");
            Assert.Contains(managerRoots.SelectMany(r => r.DescendantNodes().OfType<InvocationExpressionSyntax>()),
                i => i.Expression.ToString() == "RefreshReplayCursorEndpointIfNeeded");

            var endpointRoot = P46ExtParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs");
            var stopProp = endpointRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .Single(p => p.Identifier.ValueText == "StopRequested");
            Assert.Equal("bool", stopProp.Type.ToString());
            Assert.Contains(stopProp.Modifiers, m => m.IsKind(SyntaxKind.PublicKeyword));
            Assert.True(stopProp.DescendantNodes().OfType<BinaryExpressionSyntax>()
                .Any(b => SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("Volatile.Read(ref _stopRequested) != 0"))));
            Assert.Contains(endpointRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SyntaxFactory.AreEquivalent(i, SyntaxFactory.ParseExpression("Interlocked.Exchange(ref _stopRequested, 1)")));
            Assert.Contains(endpointRoot.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == "Access-Control-Allow-Private-Network");
            Assert.Contains(endpointRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "maxBodyBytes"
                    && v.Initializer != null
                    && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("generation.Options.MaxBodyBytes")));
            Assert.Contains(endpointRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SyntaxFactory.AreEquivalent(i, SyntaxFactory.ParseExpression("ArrayPool<byte>.Shared.Rent(maxBodyBytes + 1)")));
            Assert.Contains(endpointRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => SyntaxFactory.AreEquivalent(i, SyntaxFactory.ParseExpression("ArrayPool<byte>.Shared.Return(buffer)")));
            Assert.Contains(endpointRoot.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => SyntaxFactory.AreEquivalent(b, SyntaxFactory.ParseExpression("total > maxBodyBytes")));

            var pkgJson = P46ExtParseJson("Tools/foxglove-extensions/unity-cursor-bridge/package.json");
            var typecheckScript = pkgJson["scripts"]?["typecheck"]?.Value<string>();
            Assert.True(P46ExtHasSubstring(typecheckScript, "tsc --noEmit -p tsconfig.json && tsc --noEmit -p tsconfig.test.json"));
            var mainTsConfig = P46ExtParseJson("Tools/foxglove-extensions/unity-cursor-bridge/tsconfig.json");
            Assert.Equal(
                "../../../build/foxglove-extensions/unity-cursor-bridge/tsconfig.tsbuildinfo",
                mainTsConfig["compilerOptions"]?["tsBuildInfoFile"]?.Value<string>());
            var testTsConfig = P46ExtParseJson("Tools/foxglove-extensions/unity-cursor-bridge/tsconfig.test.json");
            Assert.Equal(
                "../../../build/foxglove-extensions/unity-cursor-bridge/tsconfig.test.tsbuildinfo",
                testTsConfig["compilerOptions"]?["tsBuildInfoFile"]?.Value<string>());
            var testIncludes = ((JArray)testTsConfig["include"]).Values<string>().ToArray();
            Assert.Contains("src/**/*.ts", testIncludes);
            Assert.Contains("tests/**/*.ts", testIncludes);
            Assert.Empty((JArray)testTsConfig["exclude"]);
        }

        [Fact]
        public void PointCloudFanoutAndProbeScriptBindingContracts()
        {
            var fanout = ParseCSharp_S09("Unity2Foxglove/Assets/Scripts/ManualAcceptance/DracoPointCloudFanoutSource.cs");
            foreach (var name in new[] { "_rawPublisher", "_compressedPublisher" })
            {
                Assert.Contains(fanout.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                    f => f.Declaration.Type.ToString() == "FoxglovePointCloudPublisher"
                        && f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));
                Assert.Contains(fanout.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == name + ".SetFrame"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].Expression.ToString() == "frame");
            }
            Assert.Contains(fanout.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_pointCount"
                    && v.Initializer?.Value is LiteralExpressionSyntax lit
                    && lit.Token.Value is 1000));

            var scriptPath = Path.Combine(TestSources.RepoRoot, ProbeTestPath_S09.Replace('/', Path.DirectorySeparatorChar));
            var bytes = File.ReadAllBytes(scriptPath);
            var actualHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            Assert.Equal(ProbeTestSha256_S09, actualHash);
        }

        [Fact]
        public void PointCloudInspectorAndSmokeSourceContracts()
        {
            var pcEditor = ParseCSharp_S10("Packages/backends/dev.terun.foxglove/Editor/Publishers/FoxglovePointCloudPublisherEditor.cs");
            Assert.Contains(pcEditor.DescendantNodes().OfType<AttributeSyntax>(),
                a => a.Name.ToString() == "CustomEditor"
                     && a.ArgumentList?.Arguments.Single().ToString() == "typeof(FoxglovePointCloudPublisher)");
            Assert.NotNull(GetMethod(pcEditor, "DrawGeneralSection"));
            AssertHasStringLiteral(pcEditor, "Point Budget");
            AssertHasStringLiteral(pcEditor, "Publish Rate");
            AssertHasStringLiteral(pcEditor, "Encoding Policy");
            Assert.DoesNotContain(pcEditor.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression)
                     && (l.Token.ValueText == "Transform Fallback Sources" || l.Token.ValueText == "Point Sources"));
            AssertIdentifierToken(pcEditor, "_voxelSizeMeters");
            var voxelBranch = pcEditor.DescendantNodes().OfType<IfStatementSyntax>()
                .First(s => s.Condition.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                    .Any(ma => ma.ToString() == "PointCloudSamplingMode.VoxelGrid"));
            AssertHasStringLiteralContaining(voxelBranch.Statement, "Voxel Size Meters");
            AssertHasStringLiteral(pcEditor, "Effective Publish Rate Hz");
            AssertHasStringLiteral(pcEditor, "Supported Encodings");
            AssertHasStringLiteral(pcEditor, "Effective Encoding");
            AssertHasStringLiteralContaining(pcEditor, "first source point");
            AssertHasStringLiteralContaining(pcEditor, "no live subscriber");

            var smoke = ParseCSharp_S10("Unity2Foxglove/Assets/Scripts/PointCloud/PointCloudSmokeSource.cs");
            var smokeClass = Assert.Single(smoke.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == "PointCloudSmokeSource");
            Assert.Contains(smokeClass.AttributeLists.SelectMany(al => al.Attributes),
                a => a.Name.ToString() == "RequireComponent"
                     && a.ArgumentList?.Arguments.Single().ToString() == "typeof(FoxglovePointCloudPublisher)");
            var pointCountField = Assert.Single(smokeClass.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_pointCount"));
            Assert.Equal("1000", pointCountField.Declaration.Variables.Single().Initializer?.Value.ToString());
            var frameIdField = Assert.Single(smokeClass.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_frameId"));
            Assert.Equal("\"unity_world\"", frameIdField.Declaration.Variables.Single().Initializer?.Value.ToString());
            AssertInvokedMethod(smokeClass, "SetFrame");
            AssertIdentifierToken(smokeClass, "PointCloudFrame");
            AssertIdentifierToken(smokeClass, "PointCloudPoint");
            AssertFieldExists(smokeClass, "_animate");
            AssertFieldExists(smokeClass, "_includeIntensity");

            AssertPythonRegressionPinnedAndRegistered(ProbeTestPath_S10, ProbeTestModule, ProbeTestSha256_S10);
        }

        [Fact]
        public void OwnershipProbeAndAcceptanceSurfaceContracts()
        {
            const string probePath = "Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase179Ros2OwnershipProbe.cs";
            var probeEditor = ParseTree(probePath, R2fuEditorSymbols);
            var probePlayer = ParseTree(probePath, R2fuPlayerSymbols);
            var probeNoRos = ParseTree(probePath, new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN" });

            Assert.Contains(CollectStringLiterals(probeNoRos), s => s.Contains("ROS2 native subscription support is unavailable", StringComparison.Ordinal));
            Assert.Contains("/terun/phase179/string", CollectStringLiterals(probeEditor));
            Assert.Contains("/terun/phase179/string", CollectStringLiterals(probePlayer));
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
            Assert.Contains("TerunRos2TransportProvider", probeIds);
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
            Assert.Contains("ActiveTerunSubscriptionSessionPolicy", CollectIdentifiers(attachMethod));
            Assert.Contains(attachMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.AddAssignmentExpression) && a.Left.ToString().EndsWith("TerunSubscriptionSessionChanged", StringComparison.Ordinal));
            var detachMethod = FindMethod(probeEditor, "DetachManagerSessionPolicyObserver");
            Assert.Contains(detachMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SubtractAssignmentExpression) && a.Left.ToString().EndsWith("TerunSubscriptionSessionChanged", StringComparison.Ordinal));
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

            var slotTree = ParseTree(AdapterRoot + "/Runtime/Native/Terun/TerunRos2OwnedLatestSlot.cs", R2fuEditorSymbols);
            Assert.Contains(slotTree.DescendantNodes().OfType<ParameterSyntax>(),
                p => p.Identifier.ValueText == "replacedPending" && p.Modifiers.Any(m => m.IsKind(SyntaxKind.OutKeyword)));
            Assert.Contains(slotTree.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "replacedPending" && a.Right.IsKind(SyntaxKind.TrueLiteralExpression));

            var sampleTree = ParseTree(AdapterRoot + "/Samples~/Terun ROS2 Native Subscribe/TerunRos2NativeSubscribeSample.cs", R2fuEditorSymbols);
            var sampleFieldTypes = sampleTree.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Select(f => f.Declaration.Type.ToString())
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("std_msgs.msg.String", sampleFieldTypes);
            Assert.Contains("geometry_msgs.msg.Twist", sampleFieldTypes);
            Assert.Contains("sensor_msgs.msg.Joy", sampleFieldTypes);
            Assert.Contains("sensor_msgs.msg.Imu", sampleFieldTypes);
            Assert.Equal(4, sampleTree.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Count(m => m.ToString() == "TerunRos2TransportProvider.IdValue"));
            Assert.Contains("CopyBounded", CollectIdentifiers(sampleTree));

            var acceptanceTree = ParseTree("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase179TerunRos2NativeSubscribeAcceptance.cs", R2fuEditorSymbols);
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
                        && neqReady.Right.ToString() == "TerunRos2SubscriptionBindingState.Ready"
                        && andExpr.Right is BinaryExpressionSyntax neqReceiving
                        && neqReceiving.IsKind(SyntaxKind.NotEqualsExpression)
                        && neqReceiving.Left.ToString() == "snapshot.State"
                        && neqReceiving.Right.ToString() == "TerunRos2SubscriptionBindingState.Receiving"));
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
                "ConfigureTerunTransports",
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
            Assert.Contains(builderStrings, s => s.Contains("TerunRos2NativeSubscribeSample.exe", StringComparison.Ordinal));
            Assert.DoesNotContain(builderTree.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "AssetDatabase.ImportAsset"
                    && inv.ArgumentList.Arguments.Count >= 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "assetPath");
        }

        [Fact]
        public void BatchSmokeReflectionCacheContracts()
        {
            var p127 = ParseCSharp_S31("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs", EditorR2fuSymbols);
            var batchClass = p127.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .FirstOrDefault(c => c.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && c.Modifiers.Any(SyntaxKind.SealedKeyword)
                    && c.Identifier.ValueText == "BatchRunner");
            Assert.NotNull(batchClass);
            Assert.Contains(batchClass.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)
                    && f.Declaration.Type.ToString() == "MethodInfo"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_startExecutor"));
            Assert.Contains(batchClass.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_startExecutor"
                    && a.Right is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "typeof(ROS2UnityComponent).GetMethod");
            var ensureMethods = p127.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(m => m.Identifier.ValueText == "EnsureExecutorStarted")
                .ToList();
            Assert.Equal(2, ensureMethods.Count);
            foreach (var ensureExec in ensureMethods)
            {
                Assert.Contains(ensureExec.DescendantNodes().OfType<ConditionalExpressionSyntax>(),
                    c => c.Condition.ToString() == "_startExecutor == null"
                        && c.WhenTrue.Kind() == SyntaxKind.NullLiteralExpression
                        && c.WhenFalse.ToString() == "() => _startExecutor.Invoke(_ros2Unity, null)");
            }
            var pathGuardMethods = p127.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(m => m.Identifier.ValueText == "ContainsMachineRosPath")
                .ToList();
            Assert.Equal(2, pathGuardMethods.Count);
            foreach (var marker in new[] { "ros2_humble", "ros2_jazzy", "ros2_lyrical" })
            {
                Assert.All(pathGuardMethods, m =>
                    Assert.Contains(m.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                        inv => inv.Expression.ToString() == "normalized.Contains"
                            && inv.ArgumentList.Arguments.Count == 1
                            && inv.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                            && lit.IsKind(SyntaxKind.StringLiteralExpression)
                            && lit.Token.ValueText == marker));
            }

        }

        private static bool P46ExtHasSubstring(string text, string needle)
            => text != null && text.IndexOf(needle, StringComparison.Ordinal) >= 0;

        private static bool P46ExtHasSeq(IReadOnlyList<string> tokens, params string[] sequence)
        {
            for (var i = 0; i <= tokens.Count - sequence.Length; i++)
            {
                var ok = true;
                for (var j = 0; j < sequence.Length; j++)
                {
                    if (!string.Equals(tokens[i + j], sequence[j], StringComparison.Ordinal))
                    {
                        ok = false;
                        break;
                    }
                }
                if (ok)
                    return true;
            }
            return false;
        }

        private static (List<string> Tokens, List<string> Strings) P46ExtLexTsBundle(params string[] relativePaths)
        {
            var tokens = new List<string>();
            var strings = new List<string>();
            foreach (var rel in relativePaths)
            {
                var text = File.ReadAllText(P46ExtResolveFile(rel));
                P46ExtLexTsInto(text, tokens, strings);
            }
            return (tokens, strings);
        }

        private static void P46ExtLexTsInto(string source, List<string> tokens, List<string> strings)
        {
            var i = 0;
            var prevCanPrecedeRegex = true;
            while (i < source.Length)
            {
                var ch = source[i];
                if (char.IsWhiteSpace(ch))
                {
                    i++;
                    continue;
                }
                if (ch == '/' && i + 1 < source.Length && source[i + 1] == '/')
                {
                    i += 2;
                    while (i < source.Length && source[i] != '\n')
                        i++;
                    continue;
                }
                if (ch == '/' && i + 1 < source.Length && source[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < source.Length && !(source[i] == '*' && source[i + 1] == '/'))
                        i++;
                    i = Math.Min(i + 2, source.Length);
                    continue;
                }
                if (ch == '/' && prevCanPrecedeRegex)
                {
                    i++;
                    var inClass = false;
                    while (i < source.Length && source[i] != '\n')
                    {
                        if (source[i] == '\\' && i + 1 < source.Length)
                        {
                            i += 2;
                            continue;
                        }
                        if (source[i] == '[')
                            inClass = true;
                        else if (source[i] == ']')
                            inClass = false;
                        else if (source[i] == '/' && !inClass)
                        {
                            i++;
                            while (i < source.Length && char.IsLetter(source[i]))
                                i++;
                            break;
                        }
                        i++;
                    }
                    prevCanPrecedeRegex = false;
                    continue;
                }
                if (ch == '"' || ch == '\'')
                {
                    var quote = ch;
                    i++;
                    var sb = new StringBuilder();
                    while (i < source.Length && source[i] != quote)
                    {
                        if (source[i] == '\\' && i + 1 < source.Length)
                        {
                            sb.Append(source[i + 1]);
                            i += 2;
                        }
                        else
                        {
                            sb.Append(source[i++]);
                        }
                    }
                    if (i < source.Length)
                        i++;
                    var val = sb.ToString();
                    strings.Add(val);
                    tokens.Add("\"" + val + "\"");
                    prevCanPrecedeRegex = false;
                    continue;
                }
                if (ch == '`')
                {
                    i++;
                    var sb = new StringBuilder();
                    var interpDepth = 0;
                    while (i < source.Length)
                    {
                        if (source[i] == '\\' && i + 1 < source.Length)
                        {
                            sb.Append(source[i + 1]);
                            i += 2;
                            continue;
                        }
                        if (interpDepth == 0 && source[i] == '$' && i + 1 < source.Length && source[i + 1] == '{')
                        {
                            interpDepth = 1;
                            sb.Append("${");
                            i += 2;
                            continue;
                        }
                        if (interpDepth > 0)
                        {
                            if (source[i] == '{')
                                interpDepth++;
                            else if (source[i] == '}')
                                interpDepth--;
                            sb.Append(source[i++]);
                            continue;
                        }
                        if (source[i] == '`')
                        {
                            i++;
                            break;
                        }
                        sb.Append(source[i++]);
                    }
                    var val = sb.ToString();
                    strings.Add(val);
                    tokens.Add("\"" + val + "\"");
                    prevCanPrecedeRegex = false;
                    continue;
                }
                if (i + 2 < source.Length)
                {
                    var tri = source.Substring(i, 3);
                    if (tri == "===" || tri == "!==")
                    {
                        tokens.Add(tri);
                        i += 3;
                        prevCanPrecedeRegex = true;
                        continue;
                    }
                }
                if (i + 1 < source.Length)
                {
                    var bi = source.Substring(i, 2);
                    if (bi == "&&" || bi == "||" || bi == "==" || bi == "!=" || bi == "=>" || bi == "?." || bi == "??")
                    {
                        tokens.Add(bi);
                        i += 2;
                        prevCanPrecedeRegex = true;
                        continue;
                    }
                }
                if (char.IsLetter(ch) || ch == '_' || ch == '$')
                {
                    var start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_' || source[i] == '$'))
                        i++;
                    var ident = source.Substring(start, i - start);
                    tokens.Add(ident);
                    prevCanPrecedeRegex = ident == "return" || ident == "case" || ident == "throw" || ident == "typeof" || ident == "in" || ident == "of";
                    continue;
                }
                if (char.IsDigit(ch))
                {
                    var start = i++;
                    while (i < source.Length && (char.IsLetterOrDigit(source[i]) || source[i] == '_'))
                        i++;
                    tokens.Add(source.Substring(start, i - start));
                    prevCanPrecedeRegex = false;
                    continue;
                }
                tokens.Add(ch.ToString());
                prevCanPrecedeRegex = ch == '(' || ch == ',' || ch == '=' || ch == ':' || ch == '?' || ch == '!' || ch == '[' || ch == '{' || ch == ';' || ch == '&' || ch == '|';
                i++;
            }
        }

        private static JObject P46ExtParseJson(string relativePath)
            => JObject.Parse(File.ReadAllText(P46ExtResolveFile(relativePath)));

        private static CompilationUnitSyntax P46ExtParseSingle(string relativePath)
            => CSharpSyntaxTree.ParseText(File.ReadAllText(P46ExtResolveFile(relativePath))).GetCompilationUnitRoot();

        private static List<CompilationUnitSyntax> P46ExtParseWithPartials(string relativePath)
        {
            var fullPath = P46ExtResolveFile(relativePath);
            var dir = Path.GetDirectoryName(fullPath);
            var stem = Path.GetFileNameWithoutExtension(fullPath);
            var list = new List<CompilationUnitSyntax>
            {
                CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath)).GetCompilationUnitRoot()
            };
            foreach (var partial in Directory.GetFiles(dir, stem + ".*.cs").OrderBy(p => p, StringComparer.Ordinal))
                list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(partial)).GetCompilationUnitRoot());
            var decompDir = Path.Combine(dir, "Decomposed", stem);
            if (Directory.Exists(decompDir))
            {
                foreach (var partial in Directory.GetFiles(decompDir, "*.cs").OrderBy(p => p, StringComparer.Ordinal))
                    list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(partial)).GetCompilationUnitRoot());
            }
            return list;
        }

        private static void P46ExtAssertPythonProbe(string script, string label)
        {
            var repoRoot = Path.GetDirectoryName(P46ExtResolveFile("README.md"));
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
            Assert.True(proc.ExitCode == 0 && stdout.Trim().EndsWith("OK", StringComparison.Ordinal),
                $"{label} failed (exit={proc.ExitCode}): stdout={stdout} stderr={stderr}");
        }

        private static string P46ExtResolveFile(string relativePath)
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

        private const string ProbeTestPath_S09 = "Scripts/smoke/ros2/regression_checks/test_smoke_probe_and_msgpack_contracts.py";

        private const string ProbeTestSha256_S09 = "1e88e0278997a2504dbe25016f52d9ed1fbedc922c302e8c5822768bda713a12";

        private static SyntaxNode ParseCSharp_S09(string relativePath, string[] preprocessorSymbols = null)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var options = preprocessorSymbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetRoot();
        }

        private const string ProbeTestPath_S10 = "Scripts/smoke/ros2/regression_checks/test_pointcloud_qos_and_publish_panel_contracts.py";

        private const string ProbeTestModule = "Scripts.smoke.ros2.regression_checks.test_pointcloud_qos_and_publish_panel_contracts";

        private const string ProbeTestSha256_S10 = "58e82618917b41cc3fc43c7503f6e1f0e9f5dff21f017f8cf257d2a92c2d8908";

        private static CompilationUnitSyntax ParseCSharp_S10(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing C# file: " + relativePath);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath)).GetCompilationUnitRoot();
        }

        private static void AssertPythonRegressionPinnedAndRegistered(string relativePath, string moduleName, string expectedLfSha256)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var raw = File.ReadAllBytes(fullPath);
            var normalized = new List<byte>(raw.Length);
            for (var i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '\r' && i + 1 < raw.Length && raw[i + 1] == '\n') continue;
                normalized.Add(raw[i]);
            }
            using var sha = SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(normalized.ToArray())).Replace("-", string.Empty).ToLowerInvariant();
            Assert.Equal(expectedLfSha256, actual);

            var invPath = Path.Combine(TestSources.RepoRoot, "Scripts", "release", "regression_inventory.py");
            var inPortable = false;
            var found = false;
            foreach (var rawLine in File.ReadAllLines(invPath))
            {
                var trimmed = rawLine.Trim();
                if (trimmed == "\"portable-regression-tooling\": (") { inPortable = true; continue; }
                if (!inPortable) continue;
                if (trimmed == "),") break;
                if (trimmed == "\"" + moduleName + "\",") found = true;
            }
            Assert.True(found, $"Module {moduleName} must be registered in portable-regression-tooling lane.");
        }

        private static MethodDeclarationSyntax GetMethod(SyntaxNode root, string name)
            => Assert.Single(root.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == name);

        private static void AssertFieldExists(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));

        private static void AssertInvokedMethod(SyntaxNode root, string methodName, string receiver = null)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, methodName)
                     && (receiver == null || (i.Expression is MemberAccessExpressionSyntax ma && ma.Expression.ToString() == receiver)));

        private static void AssertIdentifierToken(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == name);

        private static void AssertHasStringLiteral(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText == expected);

        private static void AssertHasStringLiteralContaining(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains(expected, StringComparison.Ordinal));

        private static bool IsInvokedMethodName(ExpressionSyntax expr, string expected) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText == expected,
            GenericNameSyntax gen => gen.Identifier.ValueText == expected,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText == expected,
            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText == expected,
            _ => false
        };

        private const string AdapterRoot = "Packages/ros2/dev.terun.ros2.native";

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

        private static HashSet<string> CollectStringLiterals(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText)
                .ToHashSet(StringComparer.Ordinal);

        private static readonly string[] EditorR2fuSymbols = { "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };

        private static SyntaxNode ParseCSharp_S31(string relativePath, string[] preprocessorSymbols = null)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var options = preprocessorSymbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetRoot();
        }
    }
}
