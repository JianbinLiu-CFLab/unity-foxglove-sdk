// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST and JSON schema contracts for topic contract ledger integration in FoxgloveManager.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    /// <summary>
    /// Verifies structural contracts for topic contract schemas, ledger types, channel
    /// registration recording, raw recording fingerprints, and Manager lifecycle cleanup.
    /// </summary>
    [Trait("Domain", "ComponentMessagePack")]
    [Trait("Domain", "Harness")]
    public sealed class ComponentTopicContractIntegrationContractsTests
    {
        /// <summary>
        /// Verifies TopicContractItemSchema JSON fields and scope enum values, service
        /// registration metadata, requestedTopic filtering, and ledger type declarations.
        /// </summary>
        [Fact]
        public void TopicContractSchemaAndLedgerContractsHold()
        {
            var contracts = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.ComponentPublishContracts.cs");
            Assert.Contains(contracts.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables),
                v => v.Identifier.ValueText == "TopicContractServiceName");
            Assert.NotNull(FindMethod(contracts, "RegisterTopicContractService"));

            var itemSchemaDecl = contracts.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .SelectMany(f => f.Declaration.Variables)
                .Single(v => v.Identifier.ValueText == "TopicContractItemSchema");
            var schemaLiteral = Assert.IsType<LiteralExpressionSyntax>(itemSchemaDecl.Initializer?.Value);
            using var schemaDoc = JsonDocument.Parse(schemaLiteral.Token.ValueText);
            var root = schemaDoc.RootElement;
            var required = root.GetProperty("required").EnumerateArray().Select(e => e.GetString()).ToArray();
            Assert.Equal(
                new[] { "topic", "schemaName", "encoding", "ownerKind", "shapeIdentity", "schemaEncoding", "schemaFingerprint", "scope" },
                required);
            var scopeProp = root.GetProperty("properties").GetProperty("scope");
            Assert.Equal("string", scopeProp.GetProperty("type").GetString());
            Assert.Equal(
                new[] { "Live", "Recording" },
                scopeProp.GetProperty("enum").EnumerateArray().Select(e => e.GetString()).ToArray());

            var handler = FindMethod(contracts, "HandleTopicContractRequest");
            Assert.Contains(handler.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "requestedTopic");

            var guard = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Publishing/Session/ComponentPublisherChannelContractGuard.cs");
            var scopeEnum = guard.DescendantNodes().OfType<EnumDeclarationSyntax>()
                .Single(e => e.Identifier.ValueText == "TopicContractScope");
            Assert.Contains(scopeEnum.Modifiers, m => m.IsKind(SyntaxKind.InternalKeyword));

            VerifyInternalReadOnlyStruct(guard, "TopicContract");
            VerifyInternalReadOnlyStruct(guard, "TopicContractConflict");
            VerifyInternalReadOnlyStruct(guard, "TopicContractRegistration");

            var ledger = guard.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "TopicContractLedger");
            Assert.Contains(ledger.Modifiers, m => m.IsKind(SyntaxKind.InternalKeyword));
            Assert.Contains(ledger.Modifiers, m => m.IsKind(SyntaxKind.SealedKeyword));
        }

        /// <summary>
        /// Verifies channel registration records topic contracts after cache lookups, raw
        /// recording computes schema fingerprints under Recording scope, server lifecycle
        /// registers/unregisters and clears publishing session state, and IMU/Terun paths wire through.
        /// </summary>
        [Fact]
        public void ManagerPublishingAndLifecycleIntegrationContractsHold()
        {
            var publishing = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Publishing.cs");
            var schemaCore = FindMethod(publishing, "GetOrRegisterSchemaChannelCore");
            var schemaRecord = VerifyCacheCheckedBeforeRecord(schemaCore, expectedRecordArgCount: 4);
            Assert.Equal("topic", schemaRecord.ArgumentList.Arguments[0].Expression.ToString());

            var msgPackCore = publishing.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "GetOrRegisterChannel" && m.ParameterList.Parameters.Count == 5);
            var msgPackRecord = VerifyCacheCheckedBeforeRecord(msgPackCore, expectedRecordArgCount: 5);
            Assert.Equal("topic", msgPackRecord.ArgumentList.Arguments[0].Expression.ToString());
            Assert.Equal("key.schemaName", msgPackRecord.ArgumentList.Arguments[1].Expression.ToString());
            Assert.Equal("key.shapeIdentity", msgPackRecord.ArgumentList.Arguments[4].Expression.ToString());

            var rawRecording = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Publishing.MessagePack.cs");
            var tryPrepare = FindMethod(rawRecording, "TryPrepareTerunRawRecording");
            var rawCacheIf = tryPrepare.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(s => s.Condition is PrefixUnaryExpressionSyntax unary
                    && unary.IsKind(SyntaxKind.LogicalNotExpression)
                    && unary.Operand is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "_terunRawRecordingChannelCache.TryGet"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "descriptor");
            var rawRecord = rawCacheIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(i => i.Expression.ToString() == "RecordTopicContract");
            Assert.Contains(rawRecord.ArgumentList.Arguments,
                a => a.Expression is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "ComputeSchemaFingerprint"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "schema");
            Assert.Contains(rawRecord.ArgumentList.Arguments,
                a => a.Expression.ToString() == "TopicContractScope.Recording");

            var server = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var startServer = server.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "StartServer" && m.ParameterList.Parameters.Count == 0);
            Assert.Contains(startServer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "RegisterTopicContractService" && i.ArgumentList.Arguments.Count == 0);

            var cleanup = FindMethod(server, "CleanupStartupAfterFailure");
            Assert.Contains(cleanup.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FoxgloveManagerTeardownState.RunStartupCleanup"
                    && i.ArgumentList.Arguments.Any(a => a.Expression is InvocationExpressionSyntax inner
                        && inner.Expression.ToString() == "CreateStartupCleanupSteps"));

            var cleanupSteps = FindMethod(server, "CreateStartupCleanupSteps");
            Assert.Contains(cleanupSteps.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                obj => obj.Type.ToString() == "FoxgloveManagerTeardownState.StartupCleanupStep"
                    && obj.ArgumentList?.Arguments.Count == 2
                    && obj.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                    && lit.Token.ValueText == "clear publishing session state after failed startup"
                    && obj.ArgumentList.Arguments[1].Expression.ToString() == "ClearPublishingSessionState");
            Assert.Contains(cleanupSteps.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(),
                obj => obj.Type.ToString() == "FoxgloveManagerTeardownState.StartupCleanupStep"
                    && obj.ArgumentList?.Arguments.Count == 2
                    && obj.ArgumentList.Arguments[1].Expression.ToString() == "UnregisterTopicContractService");

            var stopServer = server.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "StopServer" && m.ParameterList.Parameters.Count == 1);
            Assert.Contains(stopServer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "ClearPublishingSessionState" && i.ArgumentList.Arguments.Count == 0);
            Assert.Contains(stopServer.DescendantNodes().OfType<IdentifierNameSyntax>(),
                id => id.Identifier.ValueText == "UnregisterTopicContractService");

            var imu = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Sensors/Imu/VirtualImu.cs");
            Assert.Contains(imu.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name.Identifier.ValueText == "PublishProtoFromVirtualImu");

            var terun = ParseTree("Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunTransportProviders.cs");
            Assert.Contains(terun.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression is MemberAccessExpressionSyntax ma
                    && ma.Name.Identifier.ValueText == "PublishProtoFromTerun");
        }

        private static InvocationExpressionSyntax VerifyCacheCheckedBeforeRecord(
            MethodDeclarationSyntax method,
            int expectedRecordArgCount)
        {
            var cacheIf = method.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(s => s.Condition is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "_channelCache.TryGetValue"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].Expression.ToString() == "key");
            var returnStmt = cacheIf.Statement is BlockSyntax block
                ? Assert.IsType<ReturnStatementSyntax>(block.Statements.Single())
                : Assert.IsType<ReturnStatementSyntax>(cacheIf.Statement);
            Assert.Equal("id", returnStmt.Expression?.ToString());
            var recordCall = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(i => i.Expression.ToString() == "RecordTopicContract"
                    && i.ArgumentList.Arguments.Count == expectedRecordArgCount);
            Assert.True(cacheIf.Span.End <= recordCall.SpanStart);
            return recordCall;
        }

        private static void VerifyInternalReadOnlyStruct(SyntaxNode root, string structName)
        {
            var decl = root.DescendantNodes().OfType<StructDeclarationSyntax>()
                .Single(s => s.Identifier.ValueText == structName);
            Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.InternalKeyword));
            Assert.Contains(decl.Modifiers, m => m.IsKind(SyntaxKind.ReadOnlyKeyword));
        }

        private static MethodDeclarationSyntax FindMethod(SyntaxNode root, string methodName)
        {
            return root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .First(m => m.Identifier.ValueText == methodName);
        }

        private static CompilationUnitSyntax ParseTree(string relativePath)
        {
            var text = File.ReadAllText(ResolveFile(relativePath));
            return CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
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
    }
}
