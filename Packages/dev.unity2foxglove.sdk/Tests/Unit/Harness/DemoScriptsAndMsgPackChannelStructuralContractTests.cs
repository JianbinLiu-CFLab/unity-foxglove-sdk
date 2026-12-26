// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST, XML, and script-binding structural contracts for demo scripts, point-cloud fanout, MsgPack channels, and smoke probes.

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
    public sealed class DemoScriptsAndMsgPackChannelStructuralContractTests
    {
        private const string ProbeTestPath = "Scripts/smoke/ros2/regression_checks/test_smoke_probe_and_msgpack_contracts.py";
        private const string ProbeTestModule = "Scripts.smoke.ros2.regression_checks.test_smoke_probe_and_msgpack_contracts";
        private const string ProbeTestSha256 = "1e88e0278997a2504dbe25016f52d9ed1fbedc922c302e8c5822768bda713a12";

        private static readonly string[] EditorR2fuSymbols = { "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };
        private static readonly string[] PlayerR2fuSymbols = { "UNITY_STANDALONE_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };
        private static readonly string[] EditorSymbols = { "UNITY_EDITOR", "UNITY_EDITOR_WIN" };

        [Fact]
        public void DemoRuntimeScriptHardeningContracts()
        {
            foreach (var symbols in new[] { EditorR2fuSymbols, PlayerR2fuSymbols })
            {
                var p109Ctx = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityContext.cs", symbols);
                var createNode = GetMethod(p109Ctx, "CreateNode");
                Assert.Contains(createNode.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => v.Identifier.ValueText == "normalizedName"
                        && v.Initializer?.Value is InvocationExpressionSyntax inv
                        && inv.Expression.ToString() == "NormalizeName"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].Expression.ToString() == "nodeName");
                Assert.Contains(createNode.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "_ros2Unity.CreateNode"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].Expression.ToString() == "normalizedName");
                Assert.Contains(createNode.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                    oc => oc.Type.ToString() == "Phase109Ros2ForUnityNode"
                        && oc.ArgumentList != null
                        && oc.ArgumentList.Arguments.Count == 3
                        && oc.ArgumentList.Arguments[0].Expression.ToString() == "_ros2Unity"
                        && oc.ArgumentList.Arguments[1].Expression.ToString() == "ros2Node"
                        && oc.ArgumentList.Arguments[2].Expression.ToString() == "normalizedName");

                var p109Smoke = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityStringSmoke.cs", symbols);
                AssertNullGuard(p109Smoke, "_subscription");
                AssertNullGuard(p109Smoke, "_publisher");
                Assert.Contains(GetStringLiterals(p109Smoke),
                    s => s.Contains("Phase109 endpoint creation failed:", StringComparison.Ordinal));
                AssertRunInBackgroundLease(p109Smoke);

                var p110Smoke = ParseCSharp(
                    "Unity2Foxglove/Assets/Samples/Unity2Foxglove ROS2 For Unity/0.1.0-preview.1/ROS2 For Unity External Adapter/Phase110Ros2ForUnityStringSmoke.cs",
                    symbols);
                Assert.Contains(p110Smoke.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => m.Modifiers.Any(SyntaxKind.PublicKeyword) && m.Identifier.ValueText == "ConfigureForBatch");
                AssertExpressionBodiedPublicProperty(p110Smoke, "PublishedCount", "int", "_publishedCount");
                AssertExpressionBodiedPublicProperty(p110Smoke, "LastError", "string", "_lastError");
            }

            var p110Batch = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase110StringSmokeBatchAcceptance.cs", EditorR2fuSymbols);
            Assert.Contains(p110Batch.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_smoke.ConfigureForBatch");
            Assert.Contains(p110Batch.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Declaration.Type.ToString() == "bool"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_executorsStarted"));
            Assert.Contains(p110Batch.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is IdentifierNameSyntax id && id.Identifier.ValueText == "_executorsStarted");
            AssertRunInBackgroundLease(p110Batch);

            var p125 = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase125Ros2CdrTypedDecodeAcceptance.cs", EditorSymbols);
            Assert.Contains(p125.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "DateTime.UtcNow.ToString"
                    && inv.ArgumentList.Arguments.Count == 1
                    && IsStringLiteral(inv.ArgumentList.Arguments[0].Expression, "yyyyMMdd_HHmmss_fffffff'Z'"));

            var p127 = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs", EditorR2fuSymbols);
            var snapshots = p127.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Where(m => m.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && m.ReturnType.ToString() == "int"
                    && m.Identifier.ValueText == "SnapshotReceivedCount")
                .ToList();
            Assert.Equal(2, snapshots.Count);
            Assert.Contains(snapshots, m => HasLockedReturnField(m, "_receiveGate", "_receivedCount"));
            Assert.Contains(snapshots, m => HasLockedReturnField(m, "_receiveGate", "_received"));
            Assert.Contains(GetStringLiterals(p127),
                s => s.Contains("nativeNodeDiagnostic=<unavailable:ROS2Node.node field missing>", StringComparison.Ordinal));
            AssertRunInBackgroundLease(p127);

            var demo = ParseCSharp("Unity2Foxglove/Assets/Scripts/FullDemoVisualization/FoxgloveDemoSetup.cs");
            Assert.Contains(demo.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Modifiers.Any(SyntaxKind.ConstKeyword)
                    && f.Declaration.Type.ToString() == "int"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "ClientPayloadPreviewBytes"
                        && v.Initializer?.Value is LiteralExpressionSyntax lit
                        && lit.Token.Value is 160));
            Assert.Contains(demo.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.AttributeLists.SelectMany(al => al.Attributes).Any(a => a.Name.ToString() == "SerializeField")
                    && f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Declaration.Type.ToString() == "GameObject"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_cube"));
            var tryInit = GetMethod(demo, "TryInitializeDemo");
            Assert.Equal("bool", tryInit.ReturnType.ToString());
            Assert.True(tryInit.Modifiers.Any(SyntaxKind.PrivateKeyword));
            Assert.Contains(tryInit.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Kind() == SyntaxKind.AddAssignmentExpression
                    && a.Left.ToString() == "manager.OnClientMessage"
                    && a.Right.ToString() == "OnClientMessageReceived");
            Assert.Contains(tryInit.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ownership.Add"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression is ParenthesizedLambdaExpressionSyntax lam
                    && lam.Body is AssignmentExpressionSyntax unsub
                    && unsub.Kind() == SyntaxKind.SubtractAssignmentExpression
                    && unsub.Left.ToString() == "manager.OnClientMessage"
                    && unsub.Right.ToString() == "OnClientMessageReceived");

            var resetPose = GetMethod(demo, "ResetPose");
            Assert.True(resetPose.Modifiers.Any(SyntaxKind.PrivateKeyword));
            Assert.Equal("ResetPoseResponse", resetPose.ReturnType.ToString());
            Assert.Single(resetPose.ParameterList.Parameters);
            Assert.Equal("ResetPoseRequest", resetPose.ParameterList.Parameters[0].Type?.ToString());
            Assert.Contains(resetPose.AttributeLists.SelectMany(al => al.Attributes),
                a => a.Name.ToString() == "TerunService");

            Assert.Contains(demo.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "FormatPayloadPreview"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "payload");
            Assert.Contains(demo.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "WarnInvalidScaleOnce");
        }

        [Fact]
        public void PointCloudFanoutAndProbeScriptBindingContracts()
        {
            var fanout = ParseCSharp("Unity2Foxglove/Assets/Scripts/PointCloud/Phase88PointCloudFanoutSource.cs");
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
            Assert.Contains(fanout.DescendantTrivia(),
                t => t.ToString().Contains("XYZ-only", StringComparison.Ordinal));

            var scriptPath = Path.Combine(TestSources.RepoRoot, ProbeTestPath.Replace('/', Path.DirectorySeparatorChar));
            var bytes = File.ReadAllBytes(scriptPath);
            var actualHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            Assert.Equal(ProbeTestSha256, actualHash);

            var invPath = Path.Combine(TestSources.RepoRoot, "Scripts", "release", "regression_inventory.py");
            var invText = File.ReadAllText(invPath, Encoding.UTF8);
            var marker = "\"portable-regression-tooling\": (";
            var start = invText.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(start >= 0);
            var end = invText.IndexOf("),", start, StringComparison.Ordinal);
            Assert.True(end > start);
            Assert.Contains("\"" + ProbeTestModule + "\"", invText.Substring(start, end - start), StringComparison.Ordinal);
        }

        [Fact]
        public void MsgPackChannelAndCompileSurfaceContracts()
        {
            var managerPub = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            Assert.Contains(managerPub.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Modifiers.Any(SyntaxKind.ConstKeyword)
                    && f.Declaration.Type.ToString() == "string"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "MsgPackEncoding"
                        && IsStringLiteral(v.Initializer?.Value, "msgpack")));
            Assert.Contains(managerPub.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryPrepareMsgPackPublish");

            var publishCore = GetMethod(managerPub, "PublishMsgPackCore");
            Assert.Contains(publishCore.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "GetOrRegisterChannel"
                    && inv.ArgumentList.Arguments.Count >= 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "topic"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "MsgPackEncoding");
            Assert.Contains(publishCore.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_runtime.Publish"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "channelId"
                    && inv.ArgumentList.Arguments[1].Expression is BinaryExpressionSyntax coalesce
                    && coalesce.Kind() == SyntaxKind.CoalesceExpression
                    && coalesce.Left.ToString() == "payload"
                    && coalesce.Right.ToString() == "System.Array.Empty<byte>()"
                    && inv.ArgumentList.Arguments[2].Expression.ToString() == "logTimeNs");
            Assert.Contains(publishCore.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "RecordPublishCadence"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "topic"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "MsgPackEncoding");

            var managerCh = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Channels.cs");
            Assert.Contains(managerCh.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Modifiers.Any(SyntaxKind.PublicKeyword)
                    && m.ReturnType.ToString() == "FoxgloveMsgPackChannel"
                    && m.Identifier.ValueText == "CreateMsgPackChannel"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "string"
                    && m.ParameterList.Parameters[0].Identifier.ValueText == "topic");
            var pubCh = GetMethod(managerCh, "PublishMsgPackChannel");
            Assert.Contains(pubCh.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "RecordPublishCadence"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "topic"
                    && inv.ArgumentList.Arguments[1].Expression.ToString() == "MsgPackEncoding");

            var msgPackCh = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Schemas/MsgPack/FoxgloveMsgPackChannel.cs");
            Assert.Contains(msgPackCh.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Modifiers.Any(SyntaxKind.PublicKeyword)
                    && c.Modifiers.Any(SyntaxKind.SealedKeyword)
                    && c.Identifier.ValueText == "FoxgloveMsgPackChannel");
            Assert.Contains(msgPackCh.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Modifiers.Any(SyntaxKind.PublicKeyword)
                    && m.ReturnType.ToString() == "void"
                    && m.Identifier.ValueText == "Log"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "FoxgloveMsgPackWriter"
                    && m.ParameterList.Parameters[0].Identifier.ValueText == "writer");

            var pubBase = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.cs");
            var pubBaseConfiguration = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherBase.Configuration.cs");
            Assert.Contains(pubBaseConfiguration.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Modifiers.Any(SyntaxKind.PublicKeyword)
                    && p.Modifiers.Any(SyntaxKind.VirtualKeyword)
                    && p.Type.ToString() == "bool"
                    && p.Identifier.ValueText == "SupportsMsgPackEncoding"
                    && p.ExpressionBody?.Expression is LiteralExpressionSyntax lit
                    && lit.IsKind(SyntaxKind.FalseLiteralExpression));
            Assert.Contains(pubBase.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Modifiers.Any(SyntaxKind.ProtectedKeyword)
                    && m.ReturnType.ToString() == "void"
                    && m.Identifier.ValueText == "PublishMsgPack"
                    && m.ParameterList.Parameters.Count >= 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "byte[]");
            Assert.Contains(pubBase.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_manager.TryPrepareMsgPackPublish"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "this"
                    && inv.ArgumentList.Arguments[1].ToString() == "out channelId"
                    && inv.ArgumentList.Arguments[2].NameColon?.Name.Identifier.ValueText == "requireDemand"
                    && inv.ArgumentList.Arguments[2].Expression.ToString() == "true");

            var pubGeneric = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisher.cs");
            Assert.Contains(pubGeneric.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Modifiers.Any(SyntaxKind.ProtectedKeyword)
                    && m.Modifiers.Any(SyntaxKind.VirtualKeyword)
                    && m.ReturnType.ToString() == "byte[]"
                    && m.Identifier.ValueText == "CreateMsgPackPayload"
                    && m.ParameterList.Parameters.Count == 1
                    && m.ParameterList.Parameters[0].Type?.ToString() == "TMessage"
                    && m.ExpressionBody?.Expression is LiteralExpressionSyntax lit
                    && lit.IsKind(SyntaxKind.NullLiteralExpression));
            Assert.Contains(pubGeneric.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is BinaryExpressionSyntax b
                    && b.Kind() == SyntaxKind.EqualsExpression
                    && b.Left.ToString() == "resolution.Effective"
                    && b.Right.ToString() == "PublisherEffectiveEncoding.MsgPack"
                    && s.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Any(inv => inv.Expression.ToString() == "PublishMsgPack"
                            && inv.ArgumentList.Arguments.Count == 3
                            && inv.ArgumentList.Arguments[0].Expression.ToString() == "payload"
                            && inv.ArgumentList.Arguments[1].Expression.ToString() == "unixNs"
                            && inv.ArgumentList.Arguments[2].Expression.ToString() == "resolution"));

            var pubEncoding = ParseCSharp("Packages/dev.unity2foxglove.sdk/Runtime/Components/Publishing/FoxglovePublisherEncoding.cs");
            Assert.Contains(pubEncoding.DescendantTrivia(),
                t => t.ToString().Contains("Fallback order intentionally keeps MsgPack before JSON", StringComparison.Ordinal));

            var labels = ParseCSharp("Packages/dev.unity2foxglove.sdk/Editor/Shared/PublisherEncodingEditorLabels.cs");
            var labelStrings = GetStringLiterals(labels).ToList();
            Assert.Contains(labelStrings, s => s == "MsgPack");
            Assert.Contains(labelStrings, s => s.Contains("schemaless raw channel for custom clients", StringComparison.Ordinal));
            Assert.Contains(labelStrings, s => s.Contains("Foxglove Desktop does not currently parse or render live MsgPack panels", StringComparison.Ordinal));
            Assert.Contains(labels.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression is GenericNameSyntax g
                    && g.Identifier.ValueText == "AssertLabelCount"
                    && g.TypeArgumentList.Arguments.Count == 1
                    && g.TypeArgumentList.Arguments[0].ToString() == "GlobalEncoding");
            Assert.Contains(labels.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression is GenericNameSyntax g
                    && g.Identifier.ValueText == "AssertLabelCount"
                    && g.TypeArgumentList.Arguments.Count == 1
                    && g.TypeArgumentList.Arguments[0].ToString() == "PublisherEncodingOverride");

            AssertXmlCompileInclude(
                "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj",
                "../../Runtime/Schemas/MsgPack/FoxgloveMsgPackWriter.cs");
            AssertXmlCompileInclude(
                "Packages/dev.unity2foxglove.sdk/Tests/FoxgloveSdk.TestSurface.props",
                "$(MSBuildThisFileDirectory)../Runtime/Schemas/MsgPack/FoxgloveMsgPackWriter.cs");

            var smoke = ParseCSharp("Unity2Foxglove/Assets/Scripts/Smoke/Phase168MsgPackSmoke.cs");
            Assert.Contains(smoke.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                    && f.Declaration.Type.ToString() == "bool"
                    && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_publishContinuously"
                        && v.Initializer?.Value is LiteralExpressionSyntax lit
                        && lit.IsKind(SyntaxKind.FalseLiteralExpression)));
            Assert.Contains(smoke.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_allowUnsupportedLiveWebSocketPublish"));
            var smokeStrings = GetStringLiterals(smoke).ToList();
            Assert.Contains(smokeStrings, s => s.Contains("Foxglove Desktop does not currently parse MsgPack live WebSocket channels", StringComparison.Ordinal));
            Assert.Contains(smokeStrings, s => s.Contains("Enable unsupported live WebSocket publish", StringComparison.Ordinal));
        }

        private static void AssertNullGuard(SyntaxNode root, string fieldName)
        {
            Assert.Contains(root.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is BinaryExpressionSyntax b
                    && b.Kind() == SyntaxKind.EqualsExpression
                    && b.Left.ToString() == fieldName
                    && b.Right.Kind() == SyntaxKind.NullLiteralExpression);
        }

        private static void AssertRunInBackgroundLease(SyntaxNode root)
        {
            Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "RunInBackgroundLease.Acquire");
            Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_runInBackgroundLease.Release"
                    && inv.ArgumentList.Arguments.Count == 0);
        }

        private static void AssertExpressionBodiedPublicProperty(SyntaxNode root, string propName, string typeName, string fieldName)
        {
            Assert.Contains(root.DescendantNodes().OfType<PropertyDeclarationSyntax>(),
                p => p.Modifiers.Any(SyntaxKind.PublicKeyword)
                    && p.Type.ToString() == typeName
                    && p.Identifier.ValueText == propName
                    && p.ExpressionBody?.Expression.ToString() == fieldName);
        }

        private static bool HasLockedReturnField(MethodDeclarationSyntax method, string gateName, string fieldName)
            => method.DescendantNodes().OfType<LockStatementSyntax>()
                .Any(lk => lk.Expression.ToString() == gateName
                    && lk.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>()
                        .Any(ret => ret.Expression?.ToString() == fieldName));

        private static void AssertXmlCompileInclude(string relativePath, string expectedInclude)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var doc = XDocument.Load(fullPath);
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

        private static IEnumerable<string> GetStringLiterals(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText);

        private static bool IsStringLiteral(ExpressionSyntax expression, string expected)
            => expression is LiteralExpressionSyntax lit
                && lit.IsKind(SyntaxKind.StringLiteralExpression)
                && lit.Token.ValueText == expected;

        private static SyntaxNode ParseCSharp(string relativePath, string[] preprocessorSymbols = null)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            var options = preprocessorSymbols == null
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options, path: fullPath).GetRoot();
        }
    }
}
