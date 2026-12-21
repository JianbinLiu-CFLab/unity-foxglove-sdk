// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST and XML structural contracts for manual R2FU samples, Humble runtime lifecycle, and batch smoke reflection caching.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class R2fuManualSampleAndHumbleLifecycleStructuralContractTests
    {
        private static readonly string[] EditorR2fuSymbols = { "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };
        private static readonly string[] PlayerR2fuSymbols = { "UNITY_STANDALONE_WIN", "UNITY_5_3_OR_NEWER", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };

        [Fact]
        public void ManualAdapterAndSmokeBoundaryContracts()
        {
            var optFactory = ParseCSharp("Packages/dev.unity2foxglove.ros2forunity/Runtime/Unity2FoxgloveRos2ContextFactory.cs");
            var optCreate = GetMethod(optFactory, "Create");
            Assert.True(optCreate.Modifiers.Any(SyntaxKind.PublicKeyword) && optCreate.Modifiers.Any(SyntaxKind.StaticKeyword));
            Assert.Equal("IUnity2FoxgloveRos2Context", optCreate.ReturnType.ToString());
            Assert.Empty(optCreate.ParameterList.Parameters);
            Assert.Contains(optCreate.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "Unity2FoxgloveRos2UnavailableContext.Instance");

            foreach (var symbols in new[] { EditorR2fuSymbols, PlayerR2fuSymbols })
            {
                var factory = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityContextFactory.cs", symbols);
                var create = GetMethod(factory, "Create");
                Assert.Single(create.ParameterList.Parameters);
                Assert.Equal("GameObject", create.ParameterList.Parameters[0].Type?.ToString());
                Assert.Contains(create.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                    oc => oc.Type.ToString() == "Phase109Ros2ForUnityContext");

                var ctx = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityContext.cs", symbols);
                Assert.Contains(ctx.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                    b => b.Kind() == SyntaxKind.EqualsExpression
                        && b.Left.ToString() == "typeof(T)"
                        && b.Right.ToString() == "typeof(std_msgs.msg.String)");
                Assert.Contains(GetStringLiterals(ctx),
                    s => s.Contains("Unsupported Phase109 ROS2 message type", StringComparison.Ordinal));
                Assert.Contains(ctx.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "_host.GetComponent<ROS2UnityComponent>");
                Assert.Contains(ctx.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "_host.AddComponent<ROS2UnityComponent>");
                Assert.Contains(ctx.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == "Ok");
                Assert.Contains(ctx.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => v.Identifier.ValueText == "normalizedName"
                        && v.Initializer?.Value is InvocationExpressionSyntax inv
                        && inv.Expression.ToString() == "NormalizeName");
                Assert.Contains(ctx.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "_ros2Unity.CreateNode"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].Expression.ToString() == "normalizedName");
                Assert.Contains(ctx.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                    oc => oc.Type.ToString() == "Phase109Ros2ForUnityNode"
                        && oc.ArgumentList != null
                        && oc.ArgumentList.Arguments.Count == 3
                        && oc.ArgumentList.Arguments[2].Expression.ToString() == "normalizedName");
                Assert.Contains(ctx.DescendantNodes().OfType<GenericNameSyntax>(),
                    g => g.Identifier.ValueText == "Queue");
                Assert.Contains(ctx.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => m.Identifier.ValueText == "DrainPendingCallbacks");

                var smoke = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityStringSmoke.cs", symbols);
                var smokeStrings = GetStringLiterals(smoke).ToList();
                Assert.Contains("/unity2foxglove/phase109/out", smokeStrings);
                Assert.Contains("/unity2foxglove/phase109/in", smokeStrings);
                Assert.Contains(smokeStrings, s => s.Contains("phase109 unity tick", StringComparison.Ordinal));
                Assert.Contains(smokeStrings, s => s.Contains("[Phase109Ros2ForUnityStringSmoke] received:", StringComparison.Ordinal));
                foreach (var field in new[] { "_publishedCount", "_receivedCount", "_lastReceived", "_statusMessage" })
                {
                    Assert.Contains(smoke.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                        f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == field));
                }

                var subCall = smoke.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .FirstOrDefault(inv => inv.Expression.ToString() == "_node.CreateSubscription<std_msgs.msg.String>");
                var pubCall = smoke.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .FirstOrDefault(inv => inv.Expression.ToString() == "_node.CreatePublisher<std_msgs.msg.String>");
                Assert.NotNull(subCall);
                Assert.NotNull(pubCall);
                Assert.True(subCall.SpanStart < pubCall.SpanStart,
                    "Subscription must be created before publisher.");
            }

            AssertXmlCompileInclude("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj", "Phase109Validation.cs");
        }

        [Fact]
        public void StandardMessageSampleAndMarkerArrayContracts()
        {
            foreach (var symbols in new[] { EditorR2fuSymbols, PlayerR2fuSymbols })
            {
                var p132 = ParseCSharp(
                    "Packages/dev.unity2foxglove.ros2forunity/Samples~/ROS2 Standard Message Expansion/Phase132StandardMessagesSmoke.cs",
                    symbols);
                var createStamp = GetMethod(p132, "CreateStamp");
                var nanosDecl = Assert.Single(createStamp.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                    v => v.Identifier.ValueText == "nanos");
                Assert.Equal("(uint)Math.Max(0d, Math.Round(fractional * 1000000000d))", nanosDecl.Initializer?.Value.ToString());
                Assert.Contains(createStamp.DescendantNodes().OfType<IfStatementSyntax>(),
                    s => s.Condition is BinaryExpressionSyntax b
                        && b.Kind() == SyntaxKind.GreaterThanOrEqualExpression
                        && b.Left.ToString() == "nanos"
                        && b.Right.ToString() == "1000000000u"
                        && s.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                            .Any(a => a.Left.ToString() == "sec" && a.Right.ToString() == "checked(sec + 1)")
                        && s.Statement.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                            .Any(a => a.Kind() == SyntaxKind.SubtractAssignmentExpression
                                && a.Left.ToString() == "nanos"
                                && a.Right.ToString() == "1000000000u"));
                Assert.Contains(createStamp.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "nanosec" && a.Right.ToString() == "nanos");

                var cleanup = GetMethod(p132, "CleanupRuntime");
                var execReset = cleanup.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .FirstOrDefault(a => a.Left.ToString() == "_executorStarted" && a.Right.Kind() == SyntaxKind.FalseLiteralExpression);
                var warnReset = cleanup.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .FirstOrDefault(a => a.Left.ToString() == "_warnedMissingStartExecutor" && a.Right.Kind() == SyntaxKind.FalseLiteralExpression);
                Assert.NotNull(execReset);
                Assert.NotNull(warnReset);
                Assert.True(execReset.SpanStart < warnReset.SpanStart);

                Assert.Contains(p132.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "AppDomain.CurrentDomain.GetAssemblies");
                Assert.Contains(GetStringLiterals(p132), s => s == "GetRos2ForUnityPath");
                Assert.Contains(p132.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "assembly.GetType"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].Expression.ToString() == "\"ROS2.\" + \"ROS2ForUnity\"");
                Assert.DoesNotContain(p132.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => (inv.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == "GetDirectories"
                            || inv.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == "GetDirectories")
                        && inv.ArgumentList.Arguments.Count >= 1
                        && inv.ArgumentList.Arguments[0].Expression.ToString() == "packagesRoot");
                Assert.DoesNotContain(GetStringLiterals(p132),
                    s => s.Contains("dev.unity2foxglove.ros2forunity.runtime.", StringComparison.Ordinal));

                var p130 = ParseCSharp(
                    "Packages/dev.unity2foxglove.ros2forunity/Samples~/RViz2 MarkerArray Acceptance/Phase130MarkerArrayMessageBuilder.cs",
                    symbols);
                var buildAdd = GetMethod(p130, "BuildAddOrModify");
                Assert.Contains(buildAdd.ParameterList.Parameters,
                    p => p.Identifier.ValueText == "frameId" && p.Default?.Value.ToString() == "DefaultFrameId");
                Assert.Contains(buildAdd.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "CreateAddOrModifyMarker"
                        && inv.ArgumentList.Arguments.Count == 7
                        && inv.ArgumentList.Arguments[6].Expression.ToString() == "frameId");
                var createAdd = GetMethod(p130, "CreateAddOrModifyMarker");
                Assert.Contains(createAdd.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "Header" && a.Right.ToString() == "CreateHeader(sec, nanosec, frameId)");
                var buildDelete = GetMethod(p130, "BuildDelete");
                Assert.Contains(buildDelete.ParameterList.Parameters,
                    p => p.Identifier.ValueText == "frameId" && p.Default?.Value.ToString() == "DefaultFrameId");
                Assert.Contains(buildDelete.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "CreateBaseMarker"
                        && inv.ArgumentList.Arguments.Count == 6
                        && inv.ArgumentList.Arguments[5].Expression.ToString() == "frameId");
                var createBase = GetMethod(p130, "CreateBaseMarker");
                Assert.Contains(createBase.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "Header" && a.Right.ToString() == "CreateHeader(sec, nanosec, frameId)");
                var buildDeleteAll = GetMethod(p130, "BuildDeleteAll");
                Assert.Equal(2, buildDeleteAll.ParameterList.Parameters.Count);
                Assert.Contains(buildDeleteAll.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "CreateDeleteAllMarker"
                        && inv.ArgumentList.Arguments.Count == 2);
                Assert.DoesNotContain(buildDeleteAll.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression.ToString() == "CreateBaseMarker");
                var createDeleteAll = GetMethod(p130, "CreateDeleteAllMarker");
                Assert.Contains(createDeleteAll.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "Header" && a.Right.ToString() == "CreateHeader(sec, nanosec)");
                Assert.Contains(createDeleteAll.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "Ns" && a.Right.ToString() == "string.Empty");
                Assert.Contains(createDeleteAll.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "Id" && a.Right.ToString() == "0");
                var createHeader = GetMethod(p130, "CreateHeader");
                Assert.Equal(3, createHeader.ParameterList.Parameters.Count);
                Assert.Equal("DefaultFrameId", createHeader.ParameterList.Parameters[2].Default?.Value.ToString());
                Assert.Contains(createHeader.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                    a => a.Left.ToString() == "Frame_id"
                        && a.Right is ConditionalExpressionSyntax c
                        && c.Condition.ToString() == "string.IsNullOrWhiteSpace(frameId)"
                        && c.WhenTrue.ToString() == "DefaultFrameId"
                        && c.WhenFalse.ToString() == "frameId.Trim()");
            }
        }

        [Fact]
        public void HumbleRuntimeLifecycleAndShutdownContracts()
        {
            var r2fuMain = ParseCSharp("Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/Runtime/Ros2ForUnity/Scripts/ROS2ForUnity.cs", PlayerR2fuSymbols);
            var r2fuLife = ParseCSharp("Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/Runtime/Ros2ForUnity/Scripts/Decomposed/ROS2ForUnity/ROS2ForUnity.Lifecycle.cs", PlayerR2fuSymbols);

            var checkIntegrity = GetMethod(r2fuMain, "CheckIntegrity");
            Assert.True(checkIntegrity.Modifiers.Any(SyntaxKind.PublicKeyword));
            Assert.Contains(checkIntegrity.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "GetROSVersionSourced");
            Assert.Contains(checkIntegrity.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "FailIntegrity");

            var ctor = r2fuLife.DescendantNodes().OfType<ConstructorDeclarationSyntax>()
                .FirstOrDefault(c => c.Identifier.ValueText == "ROS2ForUnity");
            Assert.NotNull(ctor);
            var checkCall = ctor.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(inv => inv.Expression.ToString() == "CheckIntegrity");
            var distroCall = ctor.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(inv => inv.Expression.ToString() == "SetStandaloneRosDistro"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "currentRos2Version");
            Assert.NotNull(checkCall);
            Assert.NotNull(distroCall);
            Assert.True(checkCall.SpanStart < distroCall.SpanStart);
            Assert.Contains(ctor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "SetStandaloneRmwImplementation");
            Assert.Contains(GetStringLiterals(ctor),
                s => s.Contains("ROS2 version: ", StringComparison.Ordinal));
            Assert.Contains(r2fuLife.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "TryReleaseNativeContextLocked");
            Assert.DoesNotContain(r2fuMain.DescendantTokens(),
                t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == "StackTrace");
            Assert.DoesNotContain(r2fuLife.DescendantTokens(),
                t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == "StackTrace");

            var comp = ParseCSharp("Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/Runtime/Ros2ForUnity/Scripts/ROS2UnityComponent.cs", PlayerR2fuSymbols);
            Assert.Contains(comp.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "runtimeShutdownRequested"));
            foreach (var name in new[] { "StopAllExecutorsForRosShutdown", "StopForRosShutdown", "DisposeNodes", "TryDetachRuntimeState" })
            {
                Assert.Contains(comp.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                    inv => inv.Expression is IdentifierNameSyntax id && id.Identifier.ValueText == name
                        || inv.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == name);
            }

            var lazy = GetMethod(comp, "LazyConstruct");
            Assert.Contains(lazy.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is IdentifierNameSyntax id && id.Identifier.ValueText == "runtimeShutdownRequested"
                    && s.Statement.DescendantNodesAndSelf().OfType<ThrowStatementSyntax>()
                        .Any(t => t.Expression is ObjectCreationExpressionSyntax oc
                            && oc.Type.ToString() == "ObjectDisposedException"
                            && oc.ArgumentList != null
                            && oc.ArgumentList.Arguments.Count == 1
                            && oc.ArgumentList.Arguments[0].Expression.ToString() == "nameof(ROS2UnityComponent)"));

            var startExec = GetMethod(comp, "StartExecutor");
            Assert.Contains(startExec.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "runtimeShutdownRequested");
            Assert.Contains(startExec.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.Kind() == SyntaxKind.EqualsExpression
                    && b.Left.ToString() == "ros2forUnity"
                    && b.Right.Kind() == SyntaxKind.NullLiteralExpression);

            var markShutdown = GetMethod(comp, "MarkRuntimeShutdown");
            Assert.Contains(markShutdown.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "ros2forUnity" && a.Right.Kind() == SyntaxKind.NullLiteralExpression);

            AssertXmlCompileInclude("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj", "Phase163_30Validation.cs");
        }

        [Fact]
        public void BatchSmokeReflectionCacheContracts()
        {
            var p127 = ParseCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase127R2FURealProjectSmoke.cs", EditorR2fuSymbols);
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

            AssertXmlCompileInclude("Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj", "Phase164_52Validation.cs");
        }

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
            return method;
        }

        private static IEnumerable<string> GetStringLiterals(SyntaxNode root)
            => root.DescendantNodes().OfType<LiteralExpressionSyntax>()
                .Where(l => l.IsKind(SyntaxKind.StringLiteralExpression))
                .Select(l => l.Token.ValueText);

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
