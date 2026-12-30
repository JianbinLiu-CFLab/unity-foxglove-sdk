// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.UnitTests.Harness;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Manager
{
    [Trait("Domain", "Manager")]
    public sealed class ManagerPolicyMigrationTests
    {
        [Fact]
        public void FoxgloveManagerPolicyMigrationAndSessionLifecycleContracts()
        {
            // Legacy policy migration runs in ISerializationCallbackReceiver.OnAfterDeserialize().
            var migrationRoot = ParseTerunContractCSharp(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunPolicyMigration.cs");
            var managerClass = Assert.Single(
                migrationRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(),
                c => c.Identifier.ValueText == "FoxgloveManager");
            Assert.Contains(managerClass.BaseList?.Types ?? default, t => t.Type.ToString() == "ISerializationCallbackReceiver");
            var afterDeserialize = Assert.Single(
                managerClass.Members.OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "OnAfterDeserialize");
            var migrateCall = Assert.Single(
                afterDeserialize.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "TerunEncodingPolicyMigration.Migrate");
            Assert.Equal(4, migrateCall.ArgumentList.Arguments.Count);
            Assert.Equal("ref _terunPolicySerializationVersion", migrateCall.ArgumentList.Arguments[0].ToString());
            Assert.Equal("legacyTerunEncoding", migrateCall.ArgumentList.Arguments[1].ToString());
            Assert.Equal("ref _defaultTerunPublishEncoding", migrateCall.ArgumentList.Arguments[2].ToString());
            Assert.Equal("ref _defaultTerunSubscriptionEncoding", migrateCall.ArgumentList.Arguments[3].ToString());

            // StartServer freezes publish and subscription sessions strictly before _runtime.StartWithSessionSetup.
            var serverRoot = ParseTerunContractCSharp(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.Server.cs");
            var startServer = Assert.Single(
                serverRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "StartServer");
            var beginPublish = Assert.Single(
                startServer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => TerunContractInvokedName(i) == "BeginTerunPublishSessionIfNeeded");
            var beginSub = Assert.Single(
                startServer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => TerunContractInvokedName(i) == "BeginTerunSubscriptionSessionIfNeeded");
            var runtimeStart = Assert.Single(
                startServer.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "_runtime.StartWithSessionSetup");
            Assert.True(beginPublish.Span.End <= runtimeStart.SpanStart
                && beginSub.Span.End <= runtimeStart.SpanStart,
                "StartServer must freeze publish and subscription session policies before starting the runtime.");

            // OnDisable and OnDestroy both end the Terun publish session via teardown orchestration.
            var managerRoot = ParseTerunContractCSharp(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.cs");
            foreach (var teardownName in new[] { "OnDisable", "OnDestroy" })
            {
                var teardown = Assert.Single(
                    managerRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                    m => m.Identifier.ValueText == teardownName);
                Assert.Contains(
                    teardown.DescendantNodes().OfType<ArgumentSyntax>(),
                    a => a.Expression.ToString() == "EndTerunPublishSession");
            }

            // NotifyTerunSubscriptionSessionChanged snapshots handlers, isolates per-subscriber exceptions, and avoids ?.Invoke.
            var subSessionRoot = ParseTerunContractCSharp(
                "Packages/backends/dev.terun.foxglove/Runtime/Components/Manager/FoxgloveManager.TerunSubscriptionSession.cs");
            var notifyMethod = Assert.Single(
                subSessionRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "NotifyTerunSubscriptionSessionChanged");
            Assert.Contains(
                notifyMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "handlers"
                     && v.Initializer?.Value.ToString() == "TerunSubscriptionSessionChanged");
            var foreachLoop = Assert.Single(notifyMethod.DescendantNodes().OfType<ForEachStatementSyntax>());
            Assert.Equal("handlers.GetInvocationList()", foreachLoop.Expression.ToString());
            var tryStmt = Assert.Single(foreachLoop.DescendantNodes().OfType<TryStatementSyntax>());
            Assert.Contains(
                tryStmt.Block.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "((Action<TerunSubscriptionSessionPolicy>)subscriber)"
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
                c => c.Expression.ToString() == "TerunSubscriptionSessionChanged");

            // Generated capture encoding wiring remains emitted by PublishDispatchEmitter.
            var emitterRoot = ParseTerunContractCSharp(
                "Packages/backends/dev.terun.foxglove/Editor/Shared/FoxgloveSourceEmitter/PublishDispatchEmitter.cs");
            var emitterStrings = emitterRoot.DescendantNodes().OfType<InterpolatedStringTextSyntax>()
                .Select(t => t.TextToken.ValueText)
                .ToArray();
            Assert.Contains(emitterStrings, s => s.Contains("__terunCaptureEncoding_", StringComparison.Ordinal));
            Assert.Contains(emitterStrings, s => s.Contains("ITerunWebSocketCaptureSource.FoxgloveLog_SetWebSocketEncoding", StringComparison.Ordinal));
        }

        private static CompilationUnitSyntax ParseTerunContractCSharp(string relativePath)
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

        private static string TerunContractInvokedName(InvocationExpressionSyntax call)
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
