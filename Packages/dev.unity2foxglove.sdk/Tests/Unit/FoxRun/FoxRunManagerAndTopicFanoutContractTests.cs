// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/FoxRun
// Purpose: Roslyn AST structural contracts covering FoxgloveManager FoxRun policy migration, session lifecycle, and FoxgloveLogHub ordered bus fanout.

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.Tests.Unit.FoxRun
{
    public sealed class FoxRunManagerAndTopicFanoutContractTests
    {
        [Fact]
        public void FoxgloveManagerPolicyMigrationAndSessionLifecycleContracts()
        {
            // Legacy policy migration runs in ISerializationCallbackReceiver.OnAfterDeserialize().
            var migrationRoot = ParseFoxRunContractCSharp(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunPolicyMigration.cs");
            var managerClass = Assert.Single(
                migrationRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == "FoxgloveManager");
            Assert.Contains(managerClass.BaseList?.Types ?? default, t => t.Type.ToString() == "ISerializationCallbackReceiver");
            var afterDeserialize = Assert.Single(
                managerClass.Members.OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "OnAfterDeserialize");
            var migrateCall = Assert.Single(
                afterDeserialize.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "FoxRunEncodingPolicyMigration.Migrate");
            Assert.Equal(4, migrateCall.ArgumentList.Arguments.Count);
            Assert.Equal("ref _foxRunPolicySerializationVersion", migrateCall.ArgumentList.Arguments[0].ToString());
            Assert.Equal("legacyFoxRunEncoding", migrateCall.ArgumentList.Arguments[1].ToString());
            Assert.Equal("ref _defaultFoxRunPublishEncoding", migrateCall.ArgumentList.Arguments[2].ToString());
            Assert.Equal("ref _defaultFoxRunSubscriptionEncoding", migrateCall.ArgumentList.Arguments[3].ToString());

            // StartServer freezes publish and subscription sessions strictly before _runtime.StartWithSessionSetup.
            var serverRoot = ParseFoxRunContractCSharp(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var startServer = Assert.Single(
                serverRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "StartServer");
            var beginPublish = Assert.Single(
                startServer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => FoxRunContractInvokedName(i) == "BeginFoxRunPublishSessionIfNeeded");
            var beginSub = Assert.Single(
                startServer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => FoxRunContractInvokedName(i) == "BeginFoxRunSubscriptionSessionIfNeeded");
            var runtimeStart = Assert.Single(
                startServer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_runtime.StartWithSessionSetup");
            Assert.True(beginPublish.Span.End <= runtimeStart.SpanStart
                && beginSub.Span.End <= runtimeStart.SpanStart,
                "StartServer must freeze publish and subscription session policies before starting the runtime.");

            // OnDisable and OnDestroy both end the FoxRun publish session via teardown orchestration.
            var managerRoot = ParseFoxRunContractCSharp(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.cs");
            foreach (var teardownName in new[] { "OnDisable", "OnDestroy" })
            {
                var teardown = Assert.Single(
                    managerRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => m.Identifier.ValueText == teardownName);
                Assert.Contains(
                    teardown.DescendantNodes().OfType<ArgumentSyntax>(),
                    a => a.Expression.ToString() == "EndFoxRunPublishSession");
            }

            // NotifyFoxRunSubscriptionSessionChanged snapshots handlers, isolates per-subscriber exceptions, and avoids ?.Invoke.
            var subSessionRoot = ParseFoxRunContractCSharp(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/Manager/FoxgloveManager.FoxRunSubscriptionSession.cs");
            var notifyMethod = Assert.Single(
                subSessionRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "NotifyFoxRunSubscriptionSessionChanged");
            Assert.Contains(
                notifyMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "handlers"
                     && v.Initializer?.Value.ToString() == "FoxRunSubscriptionSessionChanged");
            var foreachLoop = Assert.Single(notifyMethod.DescendantNodes().OfType<ForEachStatementSyntax>());
            Assert.Equal("handlers.GetInvocationList()", foreachLoop.Expression.ToString());
            var tryStmt = Assert.Single(foreachLoop.DescendantNodes().OfType<TryStatementSyntax>());
            Assert.Contains(
                tryStmt.Block.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "((Action<FoxRunSubscriptionSessionPolicy>)subscriber)"
                     && i.ArgumentList.Arguments.Count == 1
                     && i.ArgumentList.Arguments[0].ToString() == "policy");
            var catchClause = Assert.Single(tryStmt.Catches);
            Assert.Null(catchClause.Filter);
            Assert.Equal("Exception", catchClause.Declaration?.Type.ToString());
            Assert.Contains(
                catchClause.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Debug.LogException");
            Assert.DoesNotContain(
                subSessionRoot.DescendantNodes().OfType<ConditionalAccessExpressionSyntax>(),
                c => c.Expression.ToString() == "FoxRunSubscriptionSessionChanged");

            // Generated capture encoding wiring remains emitted by PublishDispatchEmitter.
            var emitterRoot = ParseFoxRunContractCSharp(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.cs");
            var emitterStrings = emitterRoot.DescendantNodes().OfType<InterpolatedStringTextSyntax>()
                .Select(t => t.TextToken.ValueText)
                .ToArray();
            Assert.Contains(emitterStrings, s => s.Contains("__foxRunCaptureEncoding_", StringComparison.Ordinal));
            Assert.Contains(emitterStrings, s => s.Contains("IFoxRunWebSocketCaptureSource.FoxgloveLog_SetWebSocketEncoding", StringComparison.Ordinal));
        }

        [Fact]
        public void FoxgloveLogHubOrderedBusFanoutAndDemandGatingContracts()
        {
            // FoxgloveLogHub publishes to external transports before gating FoxgloveLog_PublishToBus on FoxgloveLog_HasBusSubscribers.
            var hubPubRoot = ParseFoxRunContractCSharp(
                "Packages/dev.unity2foxglove.sdk/Runtime/Components/FoxRun/Decomposed/FoxgloveLogHub/PublishingAndEncoding.cs");
            var transportPublish = Assert.Single(
                hubPubRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_manager.PublishGeneratedTransports");
            var demandCheck = Assert.Single(
                hubPubRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => FoxRunContractInvokedName(i) == "FoxgloveLog_HasBusSubscribers");
            var busPublish = Assert.Single(
                hubPubRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => FoxRunContractInvokedName(i) == "FoxgloveLog_PublishToBus");
            var demandDecl = Assert.Single(
                hubPubRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "demanded");
            var demandOr = Assert.IsType<BinaryExpressionSyntax>(demandDecl.Initializer?.Value);
            Assert.True(demandOr.IsKind(SyntaxKind.LogicalOrExpression));
            Assert.Equal(
                "!(source is IFoxgloveTopicBusDemandSource demand)",
                System.Text.RegularExpressions.Regex.Replace(demandOr.Left.ToString(), @"\s+", " ").Trim());
            var demandCall = Assert.IsType<InvocationExpressionSyntax>(demandOr.Right);
            Assert.Equal(
                "demand.FoxgloveLog_HasBusSubscribers",
                System.Text.RegularExpressions.Regex.Replace(demandCall.Expression.ToString(), @"\s+", "").Trim());
            Assert.Equal(2, demandCall.ArgumentList.Arguments.Count);
            Assert.Equal("topicIndex", demandCall.ArgumentList.Arguments[0].ToString());
            Assert.Equal("_topicBus", demandCall.ArgumentList.Arguments[1].ToString());
            Assert.True(transportPublish.Span.End <= demandCheck.SpanStart,
                "FoxgloveLogHub must publish generated transports before checking bus subscriber demand.");
            Assert.True(demandCheck.Span.End <= busPublish.SpanStart,
                "FoxgloveLogHub must check FoxgloveLog_HasBusSubscribers before calling FoxgloveLog_PublishToBus.");
            var demandedIf = Assert.Single(
                busPublish.Ancestors().OfType<IfStatementSyntax>(),
                ifs => ifs.Condition.ToString() == "demanded");
            Assert.Contains(busPublish, demandedIf.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>());

            // PublishDispatchEmitter gates generated bus payload construction behind !bus.HasSubscribers(...).
            var dispatchRoot = ParseFoxRunContractCSharp(
                "Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/Decomposed/PublishDispatchEmitter/PublishDispatchEmitter.Dispatch.cs");
            var emitMethod = Assert.Single(
                dispatchRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "EmitPublishToBus");
            var dispatchTextNodes = emitMethod.DescendantNodes().OfType<InterpolatedStringExpressionSyntax>()
                .Select(s => s.ToString())
                .ToArray();
            Assert.Contains(dispatchTextNodes, s => s.Contains("if (!bus.HasSubscribers(", StringComparison.Ordinal) && s.Contains("break;", StringComparison.Ordinal));
            Assert.Contains(dispatchTextNodes, s => s.Contains("return bus.HasSubscribers(", StringComparison.Ordinal));
        }

        private static CompilationUnitSyntax ParseFoxRunContractCSharp(string relativePath)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            var options = new CSharpParseOptions(preprocessorSymbols: new[]
            {
                "UNITY_5_3_OR_NEWER",
                "UNITY_EDITOR",
                "UNITY_EDITOR_WIN",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY"
            });
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static string FoxRunContractInvokedName(InvocationExpressionSyntax call)
        {
            return call.Expression switch
            {
                IdentifierNameSyntax id => id.Identifier.ValueText,
                MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText,
                _ => call.Expression.ToString()
            };
        }
    }
}
