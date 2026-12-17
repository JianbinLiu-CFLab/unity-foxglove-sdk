// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Runtime
// Purpose: Phase163-5 review regression checks for transport, queues, TLS/auth, and backpressure.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Unity.FoxgloveSDK.Tests
{
    internal static class Phase163_5Validation
    {
        public static void Validate()
        {
            Console.WriteLine();
            Console.WriteLine("=== Phase 163-5: Transport, Queues, TLS/Auth, and Backpressure Review ===");

            var root = Phase16Validation.FindRepoRoot();
            var backend = PhaseValidationSourceHelpers.ReadManagedWsBackendSources();
            var distributor = Read(root, "Packages/dev.unity2foxglove.sdk/Runtime/Transport/Security/FoxgloveCertificateDistributor.cs");
            var registry = Read(root, "Packages/dev.unity2foxglove.sdk/Tests/Runtime/PhaseValidationRegistry.cs");
            var stop = PhaseValidationSourceHelpers.SourceMethod(backend, "public virtual void Stop()");
            var broadcastText = PhaseValidationSourceHelpers.SourceMethod(backend, "public void BroadcastText(string json)");
            var broadcastBinary = PhaseValidationSourceHelpers.SourceMethod(backend, "public void BroadcastBinary(byte[] data)");
            var broadcastDataBinary = PhaseValidationSourceHelpers.SourceMethod(backend, "public void BroadcastDataBinary(byte[] data)");

            var backendRoot = CSharpSyntaxTree.ParseText(backend).GetRoot();
            var stopNode = SyntaxFactory.ParseMemberDeclaration(stop) as MethodDeclarationSyntax;
            var broadcastTextNode = SyntaxFactory.ParseMemberDeclaration(broadcastText) as MethodDeclarationSyntax;
            var broadcastBinaryNode = SyntaxFactory.ParseMemberDeclaration(broadcastBinary) as MethodDeclarationSyntax;
            var broadcastDataBinaryNode = SyntaxFactory.ParseMemberDeclaration(broadcastDataBinary) as MethodDeclarationSyntax;
            var backendInvocations = backendRoot.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
            var backendIdentifiers = backendRoot.DescendantTokens()
                .Where(t => t.IsKind(SyntaxKind.IdentifierToken))
                .Select(t => t.ValueText)
                .ToArray();

            Check(backendRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                      .Any(f => f.Declaration.Type.ToString() == "Task"
                          && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_acceptLoopTask"))
                  && backendInvocations.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("Interlocked.Exchange(ref _stopping, 1)")))
                  && backendInvocations.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("WaitForShutdownTask(acceptLoopTask, StopAcceptLoopWaitMs, \"accept loop\")")))
                  && backendInvocations.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("RunClientHandler(handler, ct)")))
                  && backendInvocations.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("WaitForClientHandlers(clientHandlers)"))),
                "163-5A: managed WebSocket stop closes the accept window and joins tracked client handlers");

            Check(backendInvocations.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("TryRegisterClient(conn, ct, out clientId, out var stopped)")))
                  && backendInvocations.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("RemoveUnannouncedClient(clientId, conn)")))
                  && backendRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                      .Any(p => p.Identifier.ValueText == "IsStopping"
                          && p.Type.ToString() == "bool"
                          && p.ExpressionBody != null
                          && SyntaxFactory.AreEquivalent(p.ExpressionBody.Expression, SyntaxFactory.ParseExpression("Volatile.Read(ref _stopping) != 0"))),
                "163-5B: late clients cannot register or fire connect events during Stop");

            Check(backendInvocations.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("Interlocked.Increment(ref _nextClientId)")))
                  && !backendInvocations.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("Interlocked.Exchange(ref _nextClientId, 0)")))
                  && stopNode != null
                  && stopNode.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                      .Any(a => SyntaxFactory.AreEquivalent(a, SyntaxFactory.ParseExpression("clients = _clients.ToArray()")))
                  && broadcastTextNode != null
                  && broadcastTextNode.DescendantNodes().OfType<InvocationExpressionSyntax>()
                      .Any(c => c.Expression is SimpleNameSyntax n && n.Identifier.ValueText == "SnapshotAnnouncedClients")
                  && broadcastBinaryNode != null
                  && broadcastBinaryNode.DescendantNodes().OfType<InvocationExpressionSyntax>()
                      .Any(c => c.Expression is SimpleNameSyntax n && n.Identifier.ValueText == "SnapshotAnnouncedClients")
                  && broadcastDataBinaryNode != null
                  && broadcastDataBinaryNode.DescendantNodes().OfType<InvocationExpressionSyntax>()
                      .Any(c => c.Expression is SimpleNameSyntax n && n.Identifier.ValueText == "SnapshotAnnouncedClients")
                  && backendRoot.DescendantNodes().OfType<ReturnStatementSyntax>()
                      .Any(r => SyntaxFactory.AreEquivalent(r.Expression, SyntaxFactory.ParseExpression("clients.ToArray()")))
                  && backendRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                      .Any(v => v.Identifier.ValueText == "totalDropped"
                          && v.Initializer != null
                          && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("Interlocked.Read(ref _totalDroppedDataFrames)")))
                  && !backendIdentifiers.Any(id => string.Equals(id, "activeDropped", StringComparison.Ordinal))
                  && backendInvocations.Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("conn.SendClose(GoingAwayCloseCode)")))
                  && backendInvocations.Any(c =>
                      (c.Expression is SimpleNameSyntax n && n.Identifier.ValueText == "NormalizeMaxFragmentedMessageFrames")
                      || (c.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText == "NormalizeMaxFragmentedMessageFrames"))
                  && backendRoot.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                      .Any(m => SyntaxFactory.AreEquivalent(m, SyntaxFactory.ParseExpression("_options.MaxFragmentedMessageFrames"))),
                "163-5C: client ids stay process-monotonic, Stop snapshots clients, broadcasts enumerate live clients, and transport limits and dropped-frame stats remain independent");

            Check(backendIdentifiers.Any(id => string.Equals(id, "EstablishedIdleTimeoutMs", StringComparison.Ordinal))
                  && backendIdentifiers.Any(id => string.Equals(id, "StartLivenessMonitor", StringComparison.Ordinal)),
                "163-5D2: established clients have an explicit idle/frame-progress deadline");

            Check(distributor.Contains("private const int MaxConcurrentClients = 10;", StringComparison.Ordinal)
                  && distributor.Contains("Interlocked.Increment(ref _activeClientHandlers)", StringComparison.Ordinal)
                  && distributor.Contains("Rejected certificate distributor client because active client limit", StringComparison.Ordinal)
                  && distributor.Contains("Interlocked.Decrement(ref _activeClientHandlers)", StringComparison.Ordinal),
                "163-5F: certificate distributor bounds concurrent local HTTP handlers");

            Check(registry.Contains("Ci(\"--phase163-5\",", StringComparison.Ordinal)
                  && registry.Contains("Phase163_5Validation.Validate, includeInDefault: false", StringComparison.Ordinal),
                "163-5G: PhaseValidationRegistry wires --phase163-5");

            Console.WriteLine("Phase 163-5: 6 checks passed.");
            Console.WriteLine();
        }

        private static string Read(string root, string relativePath)
            => File.ReadAllText(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException("[FAIL] " + message);

            Console.WriteLine("[PASS] " + message);
        }
    }
}
