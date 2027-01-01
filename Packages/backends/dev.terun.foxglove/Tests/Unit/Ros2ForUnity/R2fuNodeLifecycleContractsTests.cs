// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{
    [Trait("Domain", "Harness")]
    public sealed class R2fuNodeLifecycleContractsTests
    {
        private static readonly string UrnRepoRoot = UrnFindRepoRoot();

        [Fact]
        public void RuntimeEnvironmentRestoreAndPublisherDocContractsHold()
        {
            var guardRoot = UrnParse(
                "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimePlayModeGuard.cs",
                "UNITY_EDITOR");
            var restoreMethod = UrnSingleMethod(guardRoot, "RestoreEditorProcessEnvironment");
            Assert.True(UrnHasExactMods(restoreMethod, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("bool", restoreMethod.ReturnType.ToString());
            Assert.Empty(restoreMethod.ParameterList.Parameters);
            var shutdownCheck = restoreMethod.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(i => i.Condition.ToString() == "!IsNativeRuntimeShutdownReady()");
            var restoreVar = restoreMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "restored");
            Assert.Equal(
                "Ros2ForUnityRuntimeSelection.RestoreProcessEnvironment()",
                restoreVar.Initializer?.Value.ToString());
            var setPendingCall = restoreMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "SessionState.SetBool"
                    && inv.ArgumentList.Arguments.Count == 2
                    && inv.ArgumentList.Arguments[0].ToString() == "EnvironmentRestorePendingKey"
                    && inv.ArgumentList.Arguments[1].ToString() == "!restored");
            var returnRestored = restoreMethod.DescendantNodes().OfType<ReturnStatementSyntax>()
                .Single(r => r.Expression?.ToString() == "restored");
            Assert.True(shutdownCheck.SpanStart < restoreVar.SpanStart);
            Assert.True(restoreVar.SpanStart < setPendingCall.SpanStart);
            Assert.True(setPendingCall.SpanStart < returnRestored.SpanStart);

            Assert.True(guardRoot.DescendantNodes().OfType<IfStatementSyntax>().Any(ifs =>
                ifs.Condition.ToString() == "!RestoreEditorProcessEnvironment()"
                && ifs.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "ScheduleEnvironmentRestoreRetry"
                        && inv.ArgumentList.Arguments.Count == 0)));

            var leaseRoot = UrnParse(
                "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityEditorEnvironmentLease.cs",
                "UNITY_EDITOR");
            var restorePendingField = leaseRoot.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "restorePending"));
            Assert.True(UrnHasExactMods(restorePendingField, SyntaxKind.PrivateKeyword, SyntaxKind.StaticKeyword));
            Assert.Equal("bool", restorePendingField.Declaration.Type.ToString());

            var entryCls = leaseRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "Entry");
            var hasAppliedField = entryCls.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "HasApplied"));
            Assert.True(UrnHasExactMods(hasAppliedField, SyntaxKind.InternalKeyword));
            Assert.Equal("bool", hasAppliedField.Declaration.Type.ToString());

            var setMethod = UrnSingleMethod(leaseRoot, "Set");
            Assert.True(setMethod.DescendantNodes().OfType<IfStatementSyntax>().Any(ifs =>
                ifs.Condition.ToString() == "restorePending"
                && ifs.Statement.DescendantNodesAndSelf().OfType<LiteralExpressionSyntax>()
                    .Any(l => l.IsKind(SyntaxKind.StringLiteralExpression)
                        && l.Token.ValueText.Contains("editor environment lease is still pending cleanup", StringComparison.Ordinal))));
            Assert.True(setMethod.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v =>
                v.Identifier.ValueText == "hadApplied"
                && v.Initializer?.Value.ToString() == "entry.HasApplied"));
            Assert.True(setMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                a.Left.ToString() == "entry.HasApplied" && a.Right.ToString() == "hadApplied"));
            Assert.True(setMethod.DescendantNodes().OfType<CatchClauseSyntax>().Any(cc =>
                cc.Block.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                    a.Left.ToString() == "restorePending" && a.Right.ToString() == "true")));

            var leaseRestore = UrnSingleMethod(leaseRoot, "Restore");
            Assert.True(leaseRestore.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(inv =>
                inv.Expression.ToString() == "Apply"
                && inv.ArgumentList.Arguments.Count == 2
                && inv.ArgumentList.Arguments[0].ToString() == "pair.Key"
                && inv.ArgumentList.Arguments[1].ToString() == "current"));
            Assert.True(leaseRestore.DescendantNodes().OfType<CatchClauseSyntax>().Any(cc =>
                cc.Block.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                    a.Left.ToString() == "restorePending" && a.Right.ToString() == "true")));

            var pubRoot = UrnParse("Packages/ros2/dev.terun.ros2.native/Runtime/IUnity2FoxgloveRos2Publisher.cs");
            var pubDocs = UrnGatherComments(pubRoot);
            Assert.Contains("middleware accepted", pubDocs, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("does not mean", pubDocs, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("subscriber", pubDocs, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void NativeBridgeCleanupAndNodeReleaseOwnershipContractsHold()
        {
            var camRoot = UrnParse(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityCameraNativeBridge.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            foreach (var refreshName in new[] { "RefreshRawImageBindings", "RefreshImageBindings", "RefreshInfoBindings" })
            {
                var method = UrnSingleMethod(camRoot, refreshName);
                Assert.True(method.DescendantNodes().OfType<IfStatementSyntax>().Any(ifs =>
                    ifs.Condition.ToString() == "!existing.TryDispose()"
                    && ifs.Statement is ContinueStatementSyntax), refreshName);
            }
            var removeStale = UrnSingleMethod(camRoot, "RemoveStale");
            Assert.True(removeStale.DescendantNodes().OfType<IfStatementSyntax>().Any(ifs =>
                ifs.Condition.ToString() == "bindings[key].TryDispose()"
                && ifs.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "bindings.Remove"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].ToString() == "key")));
            var removeCompleted = UrnSingleMethod(camRoot, "RemoveCompleted");
            Assert.True(removeCompleted.DescendantNodes().OfType<IfStatementSyntax>().Any(ifs =>
                ifs.Condition.ToString() == "pair.Value.TryDispose()"
                && ifs.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                    .Any(inv => inv.Expression.ToString() == "_staleBindings.Add"
                        && inv.ArgumentList.Arguments.Count == 1
                        && inv.ArgumentList.Arguments[0].ToString() == "pair.Key")));
            var clearBindings = UrnSingleMethod(camRoot, "ClearBindings");
            Assert.Equal(3, clearBindings.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Count(inv => inv.Expression.ToString() == "RemoveCompleted"));

            var camBaseRoot = UrnParse(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityCameraBindingBase.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var camTryDispose = UrnSingleMethod(camBaseRoot, "TryDispose");
            Assert.True(UrnHasExactMods(camTryDispose, SyntaxKind.InternalKeyword));
            Assert.Equal("bool", camTryDispose.ReturnType.ToString());
            Assert.Empty(camTryDispose.ParameterList.Parameters);
            Assert.True(camTryDispose.DescendantNodes().OfType<CatchClauseSyntax>().Any(cc =>
                cc.Declaration?.Type.ToString() == "Exception"
                && cc.Declaration.Identifier.ValueText == "ex"
                && cc.Block.DescendantNodes().OfType<ReturnStatementSyntax>()
                    .Any(r => r.Expression?.ToString() == "false")));

            var pcRoot = UrnParse(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            Assert.True(pcRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Any(m => m.Identifier.ValueText == "TryDispose"
                    && UrnHasExactMods(m, SyntaxKind.InternalKeyword)
                    && m.ReturnType.ToString() == "bool"
                    && m.ParameterList.Parameters.Count == 0));
            var cleanupRos2 = UrnSingleMethod(pcRoot, "CleanupRos2");
            var removePubIf = cleanupRos2.DescendantNodes().OfType<IfStatementSyntax>()
                .First(ifs => ifs.Condition.ToString().StartsWith("!_node.RemovePublisher", StringComparison.Ordinal));
            var publishersRemovedIf = cleanupRos2.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(ifs => ifs.Condition.ToString() == "!publishersRemoved"
                    && ifs.Statement is ReturnStatementSyntax r && r.Expression == null);
            var tryRemoveNodeCall = cleanupRos2.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "_owner._ros2Unity.TryRemoveNode"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "_node");
            Assert.True(removePubIf.SpanStart < publishersRemovedIf.SpanStart);
            Assert.True(publishersRemovedIf.SpanStart < tryRemoveNodeCall.SpanStart);

            var hubRoot = UrnParse(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/TerunRos2SubscriptionHub.Lifecycle.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var stopHub = UrnSingleMethod(hubRoot, "StopBindingsAndNode");
            Assert.True(stopHub.DescendantNodes().OfType<IfStatementSyntax>().Any(ifs =>
                ifs.Condition.ToString() == "cleanupComplete && hostReleased"
                && ifs.Statement.DescendantNodesAndSelf().OfType<AssignmentExpressionSyntax>()
                    .Any(a => a.Left.ToString() == "_ros2Unity" && a.Right.ToString() == "null")));

            var inboundRoot = UrnParse(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/Ros2ForUnityTerunInboundBackend.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var nodeOwnerRoot = UrnParse(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Terun/Ros2ForUnityTerunNodeOwner.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var driverIface = nodeOwnerRoot.DescendantNodes().OfType<InterfaceDeclarationSyntax>()
                .Single(i => i.Identifier.ValueText == "ITerunRos2R2fuNodeDriver");
            Assert.True(driverIface.DescendantNodes().OfType<MethodDeclarationSyntax>().Any(m =>
                m.Identifier.ValueText == "ReleaseNode"
                && m.ReturnType.ToString() == "bool"
                && m.ParameterList.Parameters.Count == 0));
            var ownerCls = nodeOwnerRoot.DescendantNodes().OfType<ClassDeclarationSyntax>()
                .Single(c => c.Identifier.ValueText == "Ros2ForUnityTerunNodeOwner");
            Assert.True(ownerCls.DescendantNodes().OfType<FieldDeclarationSyntax>().Any(f =>
                UrnHasExactMods(f, SyntaxKind.PrivateKeyword)
                && f.Declaration.Type.ToString() == "bool"
                && f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_nodeReleaseInProgress")));
            var driverReleaseAssign = ownerCls.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .Single(a => a.Left.ToString() == "released" && a.Right.ToString() == "_driver.ReleaseNode()");
            var ifReleased = ownerCls.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(ifs => ifs.Condition.ToString() == "released"
                    && ifs.Statement.DescendantNodesAndSelf().OfType<AssignmentExpressionSyntax>()
                        .Any(a => a.Left.ToString() == "_nodeReleased" && a.Right.ToString() == "true"));
            Assert.True(driverReleaseAssign.SpanStart < ifReleased.SpanStart);
            var tryRemoveGuard = nodeOwnerRoot.DescendantNodes().OfType<IfStatementSyntax>()
                .Single(ifs => ifs.Condition.ToString() == "!_owner.TryRemoveNode(node)"
                    && ifs.Statement is ReturnStatementSyntax r && r.Expression?.ToString() == "false");
            var compareExchange = nodeOwnerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "Interlocked.CompareExchange"
                    && inv.ArgumentList.Arguments.Count == 3
                    && inv.ArgumentList.Arguments[0].ToString() == "ref _node"
                    && inv.ArgumentList.Arguments[1].ToString() == "null"
                    && inv.ArgumentList.Arguments[2].ToString() == "node");
            Assert.True(tryRemoveGuard.SpanStart < compareExchange.SpanStart);
        }

        [Fact]
        public void CameraBridgeSingleDiscoveryAndRestartRelayContractsHold()
        {
            var camRoot = UrnParse(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityCameraNativeBridge.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            var refresh = UrnSingleMethod(camRoot, "RefreshBindings");
            var camPubsVar = refresh.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "cameraPublishers"
                    && v.Initializer?.Value is InvocationExpressionSyntax inv
                    && inv.Expression.ToString() == "FindObjectsByType<FoxgloveCameraPublisher>");
            var refreshImg = refresh.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "RefreshImageBindings"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "cameraPublishers");
            var refreshRaw = refresh.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "RefreshRawImageBindings"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "cameraPublishers");
            Assert.True(camPubsVar.SpanStart < refreshImg.SpanStart);
            Assert.True(refreshImg.SpanStart < refreshRaw.SpanStart);

            foreach (var rel in new[]
            {
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityCameraInfoBinding.cs",
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.cs",
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityTransformNativeBridge.cs"
            })
            {
                var root = UrnParse(rel, "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
                Assert.True(root.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(a =>
                    a.Left.ToString() == "Transforms" && a.Right is ImplicitArrayCreationExpressionSyntax), rel);
            }

            var builderRoot = UrnParse(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityPointCloud2MessageBuilder.cs",
                "UNITY2FOXGLOVE_ROS2_FOR_UNITY");
            Assert.True(builderRoot.DescendantNodes().OfType<ArrayCreationExpressionSyntax>().Any(ac =>
                ac.Type.ElementType.ToString() == "sensor_msgs.msg.PointField"
                && ac.Type.RankSpecifiers.Count == 1
                && ac.Type.RankSpecifiers[0].Sizes.Count == 1
                && ac.Type.RankSpecifiers[0].Sizes[0].ToString() == "packedFields.Count"));

            var restartRoot = UrnParse(
                "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelection.RestartPolicy.cs",
                "UNITY_EDITOR");
            var restartMethod = UrnSingleMethod(restartRoot, "RestartEditorInCleanProcess");
            var relayCall = restartMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "Ros2ForUnityEditorRestartRelay.CreateStartInfo");
            var exitCall = restartMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Single(inv => inv.Expression.ToString() == "EditorApplication.Exit"
                    && inv.ArgumentList.Arguments.Count == 1
                    && inv.ArgumentList.Arguments[0].ToString() == "0");
            Assert.True(relayCall.SpanStart < exitCall.SpanStart);

            var inspectorRoot = UrnParse(
                "Packages/ros2/dev.terun.ros2.native/Editor/Ros2ForUnityRuntimeSelectorInspector.cs",
                "UNITY_EDITOR");
            var blockedVar = inspectorRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>()
                .Single(v => v.Identifier.ValueText == "restartBlockedByEditorState");
            var initMembers = blockedVar.Initializer.Value.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                .Select(ma => ma.ToString()).ToArray();
            Assert.Contains("EditorApplication.isCompiling", initMembers);
            Assert.Contains("EditorApplication.isUpdating", initMembers);
            Assert.True(inspectorRoot.DescendantNodes().OfType<ObjectCreationExpressionSyntax>().Any(oc =>
                oc.Type.ToString() == "EditorGUI.DisabledScope"
                && oc.ArgumentList != null
                && oc.ArgumentList.Arguments.Count == 1
                && oc.ArgumentList.Arguments[0].ToString() == "restartBlockedByEditorState"));
        }

        private static MethodDeclarationSyntax UrnSingleMethod(SyntaxNode scope, string name)
            => scope.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == name);

        private static bool UrnHasExactMods(MemberDeclarationSyntax member, params SyntaxKind[] expected)
        {
            var actual = member.Modifiers.Select(m => m.Kind()).OrderBy(k => k).ToArray();
            var wanted = expected.OrderBy(k => k).ToArray();
            return actual.SequenceEqual(wanted);
        }

        private static string UrnGatherComments(SyntaxNode node)
            => string.Join("\n", node.DescendantTrivia(descendIntoTrivia: true)
                .Where(t => t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)
                    || t.IsKind(SyntaxKind.SingleLineCommentTrivia)
                    || t.IsKind(SyntaxKind.MultiLineCommentTrivia))
                .Select(t => t.ToString()));

        private static SyntaxNode UrnParse(string relativePath, params string[] symbols)
        {
            var full = Path.Combine(UrnRepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(full), "Missing file: " + full);
            var options = symbols.Length > 0
                ? CSharpParseOptions.Default.WithPreprocessorSymbols(symbols)
                : CSharpParseOptions.Default;
            return CSharpSyntaxTree.ParseText(File.ReadAllText(full), options).GetRoot();
        }

        private static string UrnFindRepoRoot()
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
