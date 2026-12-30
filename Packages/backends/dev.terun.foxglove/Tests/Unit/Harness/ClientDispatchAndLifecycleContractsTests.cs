// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    [Trait("Domain", "Harness")]
    public sealed class ClientDispatchAndLifecycleContractsTests
    {
        private static readonly string ClientDispatchRepoRoot = ClientDispatchFindRepoRoot();

        [Fact]
        public void ManagerClientDispatchAndStopTailContractsHold()
        {
            var clientEventsRoot = ClientDispatchParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.ClientEvents.cs");
            var drain = ClientDispatchFindMethod(clientEventsRoot, "DrainClientEventQueue");
            Assert.True(ClientDispatchHasInvocation(drain, "Volatile.Read", "ref _connectionState.ChannelSessionGeneration"));
            Assert.True(ClientDispatchHasInvocation(drain, "ClientEventGenerationGate.IsCurrent", "evt.Generation", "generation"));
            Assert.True(drain.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(inv => inv.Expression.ToString() == "_clientEventDispatchState.InvokeMessage"));
            Assert.True(ClientDispatchHasInvocation(drain, "WarnClientEventRetirementDrop", "discardedEvents", "discardedBytes", "generation"));
            Assert.True(drain.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                && a.Left.ToString() == "drainIndex"
                && a.Right.ToString() == "_clientEventDrainScratch.Count"));

            var forwardersRoot = ClientDispatchParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.RuntimeForwarders.cs");
            var attach = ClientDispatchFindMethod(forwardersRoot, "AttachRuntimeForwarders");
            Assert.True(attach.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                && a.Left.ToString() == "_runtimeForwarderSession"
                && a.Right.ToString() == "session"));
            Assert.True(attach.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.AddAssignmentExpression)
                && a.Left.ToString() == "session.OnClientMessageWithEncoding"
                && a.Right.ToString() == "_clientMessageForwarder"));

            var serverRoot = ClientDispatchParse("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var detach = ClientDispatchFindMethod(serverRoot, "DetachRuntimeForwarders");
            Assert.True(detach.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.IsKind(SyntaxKind.CoalesceAssignmentExpression)
                && a.Left.ToString() == "session"
                && a.Right.ToString() == "_runtimeForwarderSession ?? _runtime?.CleanupSession"));

            var clearCall = detach.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(inv => inv.Expression.ToString() == "ClearRuntimeForwarderSessionIfDetached"
                    && inv.ArgumentList.Arguments.Count == 0);
            var throwCall = detach.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>()
                .FirstOrDefault(ca => ca.Expression.ToString() == "firstFailure"
                    && ca.WhenNotNull.ToString() == ".Throw()");
            Assert.NotNull(clearCall);
            Assert.NotNull(throwCall);
            Assert.True(clearCall.SpanStart < throwCall.SpanStart);

            var clearMethod = ClientDispatchFindMethod(serverRoot, "ClearRuntimeForwarderSessionIfDetached");
            Assert.True(clearMethod.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.Equal("void", clearMethod.ReturnType.ToString());
            Assert.Empty(clearMethod.ParameterList.Parameters);

            var startupCleanup = ClientDispatchFindMethod(serverRoot, "CleanupStartupAfterFailure");
            Assert.True(startupCleanup.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)));
            Assert.NotNull(startupCleanup.Body);
            var firstStmt = startupCleanup.Body.Statements.FirstOrDefault();
            Assert.IsType<ExpressionStatementSyntax>(firstStmt);
            Assert.Equal("RetireClientEventIngress()", ((ExpressionStatementSyntax)firstStmt).Expression.ToString());

            var stopMethod = serverRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "FoxgloveManagerTeardownState.RunStopServer"));
            var runStop = stopMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "FoxgloveManagerTeardownState.RunStopServer");
            var args = runStop.ArgumentList.Arguments;
            Assert.Equal(9, args.Count);
            Assert.Equal("ClearClientEvents", args[6].Expression.ToString());

            var resetLambda = Assert.IsType<ParenthesizedLambdaExpressionSyntax>(args[7].Expression);
            Assert.Empty(resetLambda.ParameterList.Parameters);
            Assert.Equal("_connectionState.ResetChannelIds(FirstAutoChannelId)", resetLambda.Body.ToString());

            var tailLambda = Assert.IsType<ParenthesizedLambdaExpressionSyntax>(args[8].Expression);
            Assert.Empty(tailLambda.ParameterList.Parameters);
            var tailBlock = Assert.IsType<BlockSyntax>(tailLambda.Body);
            var tailStmt = Assert.IsType<ExpressionStatementSyntax>(Assert.Single(tailBlock.Statements));
            var tailCall = Assert.IsType<InvocationExpressionSyntax>(tailStmt.Expression);
            Assert.Equal("RunComponentPublisherSessionStopTail", tailCall.Expression.ToString());
            Assert.Equal(2, tailCall.ArgumentList.Arguments.Count);
            Assert.Equal("restoreLivePublishers", tailCall.ArgumentList.Arguments[0].Expression.ToString());
            Assert.Equal("RestoreLivePublishers", tailCall.ArgumentList.Arguments[1].Expression.ToString());

            var flushCall = stopMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(inv => inv.Expression.ToString() == "FlushClientEventRetirementDrops"
                    && inv.SpanStart > runStop.SpanStart);
            Assert.NotNull(flushCall);
        }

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

            var tlsRoot = ClientDispatchParse("Packages/backends/dev.terun.foxglove/Runtime/Transport/Security/FoxgloveTlsOptions.cs");
            var tlsComments = string.Join("\n", tlsRoot.DescendantTrivia(descendIntoTrivia: true)
                .Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                .Select(t => t.ToString()));
            Assert.Contains("stores the", tlsComments, StringComparison.Ordinal);
            Assert.Contains("password as a managed string", tlsComments, StringComparison.Ordinal);
            Assert.Contains("remain in memory", tlsComments, StringComparison.Ordinal);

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
    }
}
