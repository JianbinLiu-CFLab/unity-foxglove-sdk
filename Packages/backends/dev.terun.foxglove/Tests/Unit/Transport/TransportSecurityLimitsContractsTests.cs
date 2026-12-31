// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Tests;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Transport
{
    [Trait("Domain", "Transport")]
    public sealed class TransportSecurityLimitsContractsTests
    {
        [Fact]
        public void TransportSecurityAndCoreRegistryContractsHold()
        {
            var sendQueue = ParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsSendQueue.cs");
            Assert.Contains(sendQueue.Usings, u => u.Name.ToString() == "System.Diagnostics");
            var waitUntilEmpty = FindMethod(new[] { sendQueue }, "WaitUntilEmpty");
            Assert.True(
                waitUntilEmpty.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Count(inv => inv.Expression.ToString() == "Stopwatch.GetTimestamp") >= 2);
            Assert.Contains(waitUntilEmpty.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "Stopwatch.Frequency");
            Assert.DoesNotContain(waitUntilEmpty.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "DateTime.UtcNow" || m.ToString() == "DateTime.Now");

            var certDist = ParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Transport/Security/FoxgloveCertificateDistributor.cs");
            var certConstFields = certDist.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Where(f => f.Modifiers.Any(SyntaxKind.ConstKeyword))
                .SelectMany(f => f.Declaration.Variables)
                .ToDictionary(v => v.Identifier.ValueText, v => v.Initializer?.Value.ToString(), StringComparer.Ordinal);
            Assert.Equal("4096", certConstFields["MaxRequestLineBytes"]);
            Assert.Equal("1024 * 1024", certConstFields["MaxCertificateFileBytes"]);
            var handleClient = FindMethod(new[] { certDist }, "HandleClient");
            Assert.Contains(handleClient.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ct.ThrowIfCancellationRequested");
            Assert.Contains(handleClient.DescendantNodes().OfType<CatchClauseSyntax>(),
                c => c.Declaration?.Type.ToString() == "OperationCanceledException");
            Assert.Contains(certDist.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "ReadFileWithinLimit");
            var writeFilePathOverload = certDist.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "WriteFile"
                             && m.ParameterList.Parameters.Count == 3
                             && m.ParameterList.Parameters[1].Type?.ToString() == "string");
            Assert.Contains(writeFilePathOverload.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "ReadFileWithinLimit");
            foreach (var reader in new[] { handleClient, FindMethod(new[] { certDist }, "DrainHeaders") })
            {
                var readLineCall = reader.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Single(inv => inv.Expression.ToString() == "HttpRequestSyntax.ReadLine");
                Assert.Equal(2, readLineCall.ArgumentList.Arguments.Count);
                Assert.Equal("MaxRequestLineBytes", readLineCall.ArgumentList.Arguments[1].Expression.ToString());
            }
            Assert.Contains(certDist.DescendantNodes().OfType<FieldDeclarationSyntax>(),
                f => f.Modifiers.Any(SyntaxKind.PrivateKeyword)
                     && f.Declaration.Type.ToString() == "Task"
                     && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_acceptLoopTask"));
            var start = FindMethod(new[] { certDist }, "Start");
            Assert.Contains(start.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_acceptLoopTask"
                     && a.Right is InvocationExpressionSyntax inv
                     && inv.Expression.ToString() == "Task.Run");
            var startReadLimitCalls = start.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Where(inv => inv.Expression.ToString() == "ReadFileWithinLimit"
                              && inv.ArgumentList.Arguments.Count == 2
                              && inv.ArgumentList.Arguments[1].Expression.ToString() == "MaxCertificateFileBytes")
                .ToList();
            Assert.Contains(startReadLimitCalls, inv => inv.ArgumentList.Arguments[0].Expression.ToString() == "_rootCaPath");
            Assert.Contains(startReadLimitCalls, inv => inv.ArgumentList.Arguments[0].Expression.ToString() == "_rootCaPemPath");
            Assert.DoesNotContain(start.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "File.ReadAllBytes");
            var stop = FindMethod(new[] { certDist }, "Stop");
            Assert.Contains(stop.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "StopNoLock");
            var stopNoLock = FindMethod(new[] { certDist }, "StopNoLock");
            Assert.Contains(stopNoLock.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "WaitForShutdownTask"
                       && inv.ArgumentList.Arguments.Count >= 1
                       && inv.ArgumentList.Arguments[0].Expression.ToString() == "_acceptLoopTask");
            Assert.Contains(stopNoLock.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "_clientHandlersIdle.Wait");

            var handshake = ParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsHandshakeHandler.cs");
            var httpSyntax = handshake.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "HttpRequestSyntax");
            var readLine = httpSyntax.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "ReadLine");
            Assert.True(readLine.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(inv => inv.Expression.ToString() == "stream.ReadByte") >= 2);
            Assert.Contains(readLine.DescendantNodes().OfType<ForStatementSyntax>(),
                fs => fs.Condition is BinaryExpressionSyntax cond
                      && cond.IsKind(SyntaxKind.LessThanExpression)
                      && cond.Left.ToString() == "count"
                      && cond.Right.ToString() == "maxBytes");
            Assert.Contains(readLine.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.LessThanExpression)
                     && b.Left.ToString() == "count + 1"
                     && b.Right.ToString() == "maxBytes");
            Assert.Contains(readLine.DescendantNodes().OfType<ThrowStatementSyntax>(),
                th => th.Expression is ObjectCreationExpressionSyntax oc && oc.Type.ToString() == "InvalidDataException");

            var tlsOptions = ParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Transport/Security/FoxgloveTlsOptions.cs");
            Assert.Contains(tlsOptions.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "X509KeyStorageFlags.DefaultKeySet");
            Assert.DoesNotContain(tlsOptions.DescendantNodes().OfType<MemberAccessExpressionSyntax>(),
                m => m.ToString() == "X509KeyStorageFlags.Exportable");

            var frameCodec = ParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Transport/WebSocket/WsFrameCodec.cs");
            var readFrame3 = frameCodec.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "ReadFrame" && m.ParameterList.Parameters.Count == 3);
            var readFrameStackAllocs = readFrame3.DescendantNodes().OfType<StackAllocArrayCreationExpressionSyntax>()
                .Select(s => s.Type.ToString())
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("byte[2]", readFrameStackAllocs);
            Assert.DoesNotContain(readFrame3.DescendantNodes().OfType<ArrayCreationExpressionSyntax>(),
                a => a.Type.ToString() == "byte[2]");

            var readFrameAfterHeader = FindMethod(new[] { frameCodec }, "ReadFrameAfterHeader");
            var afterHeaderStackAllocs = readFrameAfterHeader.DescendantNodes().OfType<StackAllocArrayCreationExpressionSyntax>()
                .Select(s => s.Type.ToString())
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("byte[2]", afterHeaderStackAllocs);
            Assert.Contains("byte[4]", afterHeaderStackAllocs);
            Assert.Contains("byte[8]", afterHeaderStackAllocs);
            var afterHeaderHeapAllocs = readFrameAfterHeader.DescendantNodes().OfType<ArrayCreationExpressionSyntax>()
                .Select(a => a.Type.ToString())
                .ToHashSet(StringComparer.Ordinal);
            Assert.DoesNotContain("byte[2]", afterHeaderHeapAllocs);
            Assert.DoesNotContain("byte[4]", afterHeaderHeapAllocs);
            Assert.DoesNotContain("byte[8]", afterHeaderHeapAllocs);

            var assetRegistry = ParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Core/Assets/FoxgloveAssetRegistry.cs");
            Assert.Contains(assetRegistry.DescendantNodes().OfType<QualifiedNameSyntax>(),
                q => q.ToString() == "System.Security.SecurityException");
            Assert.Contains(assetRegistry.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "NormalizeUriPrefix");
            Assert.Contains(FindMethod(new[] { assetRegistry }, "RegisterRoot")
                    .DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "NormalizeUriPrefix");

            var serviceRegistry = ParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Core/Services/FoxgloveServiceRegistry.cs");
            var sweepTimeouts = FindMethod(new[] { serviceRegistry }, "SweepTimeouts");
            Assert.Contains(sweepTimeouts.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "call.Fail");
            Assert.DoesNotContain(sweepTimeouts.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "RemovePendingCall" || inv.Expression.ToString() == "_pending.Remove");
            var drainCompletedTo = FindMethod(new[] { serviceRegistry }, "DrainCompletedTo");
            Assert.Contains(drainCompletedTo.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                inv => inv.Expression.ToString() == "RemovePendingCall");

            var paramSubs = ParseSingle("Packages/backends/dev.terun.foxglove/Runtime/Core/Registries/ParameterSubscriptionRegistry.cs");
            var unsubscribe = FindMethod(new[] { paramSubs }, "Unsubscribe");
            Assert.Contains(unsubscribe.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression)
                     && b.Left.ToString() == "subs"
                     && b.Right.IsKind(SyntaxKind.NullLiteralExpression));
        }

        private static MethodDeclarationSyntax FindMethod(IEnumerable<CompilationUnitSyntax> roots, string name, int? paramCount = null)
        {
            var matches = roots
                .SelectMany(r => r.DescendantNodes().OfType<MethodDeclarationSyntax>())
                .Where(m => m.Identifier.ValueText == name
                            && (!paramCount.HasValue || m.ParameterList.Parameters.Count == paramCount.Value))
                .ToList();
            Assert.True(matches.Count == 1, $"Expected 1 method {name}(params={paramCount}), found {matches.Count}");
            return matches[0];
        }

        private static CompilationUnitSyntax ParseSingle(string relativePath)
        {
            var full = Path.Combine(TestRepoRootLocator.FindRepoRoot(), relativePath.Replace('/', Path.DirectorySeparatorChar));
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full)).GetCompilationUnitRoot();
        }
    }
}
