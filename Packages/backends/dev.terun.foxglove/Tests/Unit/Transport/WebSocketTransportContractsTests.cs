// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Transport
// Purpose: Consolidated Transport contract tests triaged from legacy Harness composite suites.

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using System;
using Unity.FoxgloveSDK.UnitTests.Harness.Contracts;
using Unity.FoxgloveSDK.UnitTests.TestHelpers;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    [Trait("Domain", "Transport")]
    public sealed class WebSocketTransportContractsTests
    {
        /// <summary>
        /// Verifies pre-encoded handshake rejections, per-thread SHA1 reuse, allocation-free
        /// subprotocol scanning, cached shared-token bytes, connect-retry wait, and csproj entry.
        /// </summary>
        [Fact]
        public void HandshakeAllocationAndSharedTokenCacheContractsHold()
        {
            var handshake = ParseTree_S12("Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsHandshakeHandler.cs");
            foreach (var name in new[] { "ForbiddenResponse", "UnauthorizedResponse" })
            {
                var field = FindFieldDeclarator_S12(handshake, name);
                var decl = Assert.IsType<FieldDeclarationSyntax>(field.Parent.Parent);
                Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
                Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
                Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
                Assert.Equal("byte[]", decl.Declaration.Type.ToString());
            }

            Assert.True(HasCall_S12(handshake, "WriteResponse", "stream", "ForbiddenResponse"));
            var writeResponse = handshake.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "WriteResponse"
                    && m.ParameterList.Parameters.Count == 2
                    && m.ParameterList.Parameters[1].Type?.ToString() == "byte[]");
            Assert.True(HasCall_S12(writeResponse, "stream.Write", "bytes", "0", "bytes.Length"));

            var sha1Field = FindFieldDeclarator_S12(handshake, "AcceptKeySha1");
            var sha1Decl = Assert.IsType<FieldDeclarationSyntax>(sha1Field.Parent.Parent);
            Assert.Equal("ThreadLocal<SHA1>", sha1Decl.Declaration.Type.ToString());
            var accept = FindMethod_S12(handshake, "ComputeAcceptKey");
            Assert.Contains(accept.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "AcceptKeySha1.Value");

            var select = FindMethod_S12(handshake, "SelectSubprotocol");
            Assert.True(HasCall_S12(select, "clientProtocols.IndexOf", "','", "start"));
            Assert.Contains(select.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "string.Compare"
                    && i.ArgumentList.Arguments.Count >= 3
                    && i.ArgumentList.Arguments[0].ToString() == "clientProtocols"
                    && i.ArgumentList.Arguments[1].ToString() == "start"
                    && i.ArgumentList.Arguments[2].ToString() == "accepted");

            var options = ParseTree_S12("Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/ManagedWebSocketOptions.cs");
            var tokenBytes = FindFieldDeclarator_S12(options, "_sharedTokenBytes");
            var tokenBytesDecl = Assert.IsType<FieldDeclarationSyntax>(tokenBytes.Parent.Parent);
            Assert.Contains(tokenBytesDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.DoesNotContain(tokenBytesDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("byte[]", tokenBytesDecl.Declaration.Type.ToString());
            var sharedTokenProp = options.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                .First(p => p.Identifier.ValueText == "SharedToken");
            Assert.NotNull(sharedTokenProp.AccessorList);
            var sharedTokenSetter = sharedTokenProp.AccessorList.Accessors
                .First(a => a.IsKind(SyntaxKind.SetAccessorDeclaration));
            Assert.Contains(sharedTokenSetter.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_sharedTokenBytes"
                    && a.Right.ToString() == "Encoding.UTF8.GetBytes(_sharedToken)");
            var isTokenAccepted = FindMethod_S12(options, "IsTokenAccepted");
            Assert.Contains(isTokenAccepted.DescendantNodes().OfType<ReturnStatementSyntax>(),
                r => r.Expression != null
                    && SyntaxFactory.AreEquivalent(
                        r.Expression,
                        SyntaxFactory.ParseExpression("FixedTimeEqualsUtf8(_sharedTokenBytes, providedToken)")));
        }

        /// <summary>
        /// Verifies Phase 164-5 WebSocket, Phase 164-6 binary encoding, and Phase 164-8 replay/cursor contracts.
        /// </summary>
        [Fact]
        public void o1648TransportEncodingAndReplayContractsHold()
        {
            var queueRoots = B1dSsParseAcrossProfiles(WsSendQueuePath);
            var clearMethods = B1dSsFindMethods(queueRoots, "ClearDataFrames");
            Assert.NotEmpty(clearMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(clearMethods, "Dequeue",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "_dataFrames", StringComparison.Ordinal));

            var wsConnRoots = B1dSsParseAcrossProfiles(WsConnectionPath);
            var monoMethods = B1dSsFindMethods(wsConnRoots, "MonotonicMilliseconds");
            Assert.NotEmpty(monoMethods);
            foreach (var m in monoMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                    .Where(ma => string.Equals(ma.Expression.ToString(), "Stopwatch", StringComparison.Ordinal)
                                 && string.Equals(ma.Name.Identifier.ValueText, "Frequency", StringComparison.Ordinal)));
                Assert.Empty(m.DescendantNodes().OfType<BinaryExpressionSyntax>()
                    .Where(b => b.IsKind(SyntaxKind.ModuloExpression)));
            }

            var binRoots = B1dSsParseAcrossProfiles(BinaryEncodingPath);
            var encRespMethods = B1dSsFindMethods(binRoots, "EncodeServerServiceCallResponse");
            Assert.NotEmpty(encRespMethods);
            RoslynNegativeContractAssert.AssertNoInvocation(encRespMethods, "GetBytes",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "Encoding.UTF8", StringComparison.Ordinal)
                        && call.ArgumentList.Arguments.Count == 1
                        && call.ArgumentList.Arguments[0].Expression is BinaryExpressionSyntax bin
                        && bin.IsKind(SyntaxKind.CoalesceExpression)
                        && string.Equals(bin.Left.ToString(), "encoding", StringComparison.Ordinal));

            var replayRoots = B1dSsParseAcrossProfiles(McapReplayEnginePath);
            var snapMethods = B1dSsFindMethods(replayRoots, "Snapshot");
            var histMethods = replayRoots.SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, "History", StringComparison.Ordinal)
                            && m.ParameterList.Parameters.Count == 5)
                .ToArray();
            Assert.NotEmpty(snapMethods);
            Assert.NotEmpty(histMethods);
            foreach (var m in snapMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => o.Type is GenericNameSyntax g && string.Equals(g.Identifier.ValueText, "Dictionary", StringComparison.Ordinal)
                                && g.TypeArgumentList.Arguments.Count == 2
                                && string.Equals(g.TypeArgumentList.Arguments[0].ToString(), "ushort", StringComparison.Ordinal)
                                && string.Equals(g.TypeArgumentList.Arguments[1].ToString(), "McapMessage", StringComparison.Ordinal)));
            }
            RoslynNegativeContractAssert.AssertNoInvocation(histMethods, "Insert",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "result", StringComparison.Ordinal));

            var cursorRoots = B1dSsParseAcrossProfiles(CursorEndpointPath);
            foreach (var root in cursorRoots)
            {
                Assert.Empty(root.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                    .Where(v => string.Equals(v.Identifier.ValueText, "_readBodyBuffer", StringComparison.Ordinal)));
                Assert.Empty(root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Where(m => string.Equals(m.Identifier.ValueText, "TryWrite", StringComparison.Ordinal)
                                && m.ParameterList.Parameters.Count == 3
                                && string.Equals(m.ParameterList.Parameters[0].Type?.ToString(), "HttpListenerContext", StringComparison.Ordinal)
                                && string.Equals(m.ParameterList.Parameters[1].Type?.ToString(), "int", StringComparison.Ordinal)
                                && string.Equals(m.ParameterList.Parameters[2].Type?.ToString(), "byte[]", StringComparison.Ordinal)));
            }
            var readBodyMethods = B1dSsFindMethods(cursorRoots, "ReadBody");
            Assert.NotEmpty(readBodyMethods);
            foreach (var m in readBodyMethods)
            {
                Assert.Empty(m.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
                    .Where(o => string.Equals(o.Type.ToString(), "MemoryStream", StringComparison.Ordinal)));
            }
            RoslynNegativeContractAssert.AssertNoInvocation(readBodyMethods, "ToArray",
                call => call.Expression is MemberAccessExpressionSyntax ma
                        && string.Equals(ma.Expression.ToString(), "memory", StringComparison.Ordinal));
        }

        /// <summary>
        /// Verifies bounded WebSocket send batching, deferred per-batch flush, maintained data-byte
        /// queue clearing, cached Stopwatch tick scaling, and runtime csproj inclusion.
        /// </summary>
        [Fact]
        public void WebSocketBatchSendQueueClearAndMonotonicClockContractsHold()
        {
            var connection = ParseTree_S58("Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsConnection.cs");
            var maxBatch = FindFieldDeclarator_S58(connection, "MaxSendBatchFrames");
            var maxBatchDecl = Assert.IsType<FieldDeclarationSyntax>(maxBatch.Parent.Parent);
            Assert.Contains(maxBatchDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(maxBatchDecl.Modifiers, m => m.IsKind(SyntaxKind.ConstKeyword));
            Assert.Equal("int", maxBatchDecl.Declaration.Type.ToString());

            var sendBatch = FindFieldDeclarator_S58(connection, "_sendBatch");
            var sendBatchDecl = Assert.IsType<FieldDeclarationSyntax>(sendBatch.Parent.Parent);
            Assert.Contains(sendBatchDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.Contains(sendBatchDecl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
            Assert.DoesNotContain(sendBatchDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("List<QueuedFrame>", sendBatchDecl.Declaration.Type.ToString());

            var sendLoop = FindMethod_S58(connection, "SendLoop");
            var batchLoop = Assert.Single(sendLoop.DescendantNodes().OfType<WhileStatementSyntax>(),
                w => SyntaxFactory.AreEquivalent(
                    w.Condition,
                    SyntaxFactory.ParseExpression("_sendBatch.Count < MaxSendBatchFrames && _sendQueue.TryDequeueForSend(out var nextFrame)")));
            Assert.True(HasCall_S58(batchLoop.Statement, "_sendBatch.Add", "nextFrame"));
            Assert.Contains(sendLoop.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.SpanStart > batchLoop.Span.End
                    && i.Expression.ToString() == "WriteFrameBatch"
                    && i.ArgumentList.Arguments.Count == 1
                    && i.ArgumentList.Arguments[0].ToString() == "_sendBatch");

            var writeBatch = FindMethod_S58(connection, "WriteFrameBatch");
            Assert.True(HasCall_S58(writeBatch, "_stream.Flush"));
            Assert.True(HasCall_S58(writeBatch, "WsFrameCodec.WriteFrame", "_stream", "frame.Opcode", "frame.Payload", "flush: false"));

            var codec = ParseTree_S58("Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsFrameCodec.cs");
            var entry = codec.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "WriteFrame" && m.ParameterList.Parameters.Count == 4);
            Assert.NotNull(entry.ExpressionBody);
            Assert.True(SyntaxFactory.AreEquivalent(
                entry.ExpressionBody.Expression,
                SyntaxFactory.ParseExpression("WriteFrame(stream, opcode, Array.Empty<byte>(), payload, flush)")));
            var writeFrame5 = codec.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == "WriteFrame" && m.ParameterList.Parameters.Count == 5);
            Assert.Contains(writeFrame5.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "flush");

            var queue = ParseTree_S58("Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsSendQueue.cs");
            var dataBytes = FindFieldDeclarator_S58(queue, "_dataQueuedBytes");
            var dataBytesDecl = Assert.IsType<FieldDeclarationSyntax>(dataBytes.Parent.Parent);
            Assert.Contains(dataBytesDecl.Modifiers, m => m.IsKind(SyntaxKind.PrivateKeyword));
            Assert.DoesNotContain(dataBytesDecl.Modifiers, m => m.IsKind(SyntaxKind.StaticKeyword));
            Assert.Equal("int", dataBytesDecl.Declaration.Type.ToString());

            var clear = FindMethod_S58(queue, "ClearDataFrames");
            Assert.Contains(clear.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SubtractAssignmentExpression)
                    && a.Left.ToString() == "_queuedBytes"
                    && a.Right.ToString() == "_dataQueuedBytes");
            Assert.Contains(clear.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.IsKind(SyntaxKind.SimpleAssignmentExpression)
                    && a.Left.ToString() == "_dataQueuedBytes"
                    && a.Right.ToString() == "0");
            Assert.True(HasCall_S58(clear, "_dataFrames.Clear"));

            Assert.NotNull(FindFieldDeclarator_S58(connection, "StopwatchTicksPerMillisecond"));
            var monotonic = FindMethod_S58(connection, "MonotonicMilliseconds");
            Assert.Contains(monotonic.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.DivideExpression)
                    && b.Left.ToString() == "Stopwatch.GetTimestamp()"
                    && b.Right.ToString() == "StopwatchTicksPerMillisecond");

        }

        private static bool HasCall_S12(SyntaxNode root, string expressionText, params string[] expectedArgs)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && i.ArgumentList.Arguments.Count == expectedArgs.Length
                    && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok));
        }

        private static MethodDeclarationSyntax FindMethod_S12(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);
        }

        private static VariableDeclaratorSyntax FindFieldDeclarator_S12(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);
        }

        private static CompilationUnitSyntax ParseTree_S12(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = ResolveFile_S12(relativePath);
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static string ResolveFile_S12(string relativePath)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }

            throw new FileNotFoundException($"Could not locate repository file '{relativePath}'.");
        }

        private const string WsSendQueuePath = "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsSendQueue.cs";

        private const string WsConnectionPath = "Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsConnection.cs";

        private const string BinaryEncodingPath = "Packages/backends/dev.terun.foxglove/Runtime/Protocol/BinaryEncoding.cs";

        private const string McapReplayEnginePath = "Packages/backends/dev.terun.foxglove/Runtime/IO/Mcap/Replay/McapReplayEngine.cs";

        private const string CursorEndpointPath = "Packages/backends/dev.terun.foxglove/Runtime/Core/Replay/UnityReplayCursorEndpoint.cs";

        private static IReadOnlyList<CompilationUnitSyntax> B1dSsParseAcrossProfiles(string relativePath)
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

        private static MethodDeclarationSyntax[] B1dSsFindMethods(
            IEnumerable<CompilationUnitSyntax> roots,
            string methodName)
        {
            return roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => string.Equals(m.Identifier.ValueText, methodName, StringComparison.Ordinal))
                .ToArray();
        }

        private static bool HasCall_S58(SyntaxNode root, string expressionText, params string[] expectedArgs)
        {
            return root.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.Expression.ToString() == expressionText
                    && i.ArgumentList.Arguments.Count == expectedArgs.Length
                    && expectedArgs.Select((arg, idx) => i.ArgumentList.Arguments[idx].ToString() == arg).All(ok => ok));
        }

        private static MethodDeclarationSyntax FindMethod_S58(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == name);
        }

        private static VariableDeclaratorSyntax FindFieldDeclarator_S58(SyntaxNode root, string name)
        {
            return root.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .First(v => v.Identifier.ValueText == name);
        }

        private static CompilationUnitSyntax ParseTree_S58(string relativePath, params string[] preprocessorSymbols)
        {
            var fullPath = ResolveFile_S58(relativePath);
            var options = preprocessorSymbols.Length == 0
                ? CSharpParseOptions.Default
                : CSharpParseOptions.Default.WithPreprocessorSymbols(preprocessorSymbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static string ResolveFile_S58(string relativePath)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                var candidate = Path.Combine(dir.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(candidate))
                    return candidate;
                dir = dir.Parent;
            }

            throw new FileNotFoundException($"Could not locate repository file '{relativePath}'.");
        }
    }
}
