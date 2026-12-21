// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit/Harness
// Purpose: Roslyn AST and csproj XML structural contracts for Phase 111F R2FU runtime lifecycle.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{
    public sealed class R2fuRuntimeLifecycleStructuralContractTests
    {
        private const string ScriptContractTestPath = "Scripts/smoke/ros2/regression_checks/test_rviz_and_r2fu_script_contracts.py";
        private const string ScriptContractTestModule = "Scripts.smoke.ros2.regression_checks.test_rviz_and_r2fu_script_contracts";
        private const string ScriptContractTestSha256 = "12faf95d5edffc1bbae6e9fdf2c7ae3a0d4dca747485cde6f29f815ffbce1eee";
        private const string RuntimeScripts = "Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts";
        private const string SamplePath = "Packages/dev.unity2foxglove.ros2forunity/Samples~/ROS2 For Unity External Adapter";

        [Fact]
        public void Phase111FAdapterAndManualAcceptanceLifecycleContracts()
        {
            var shellRoot = ParseR2fuCSharp("Packages/dev.unity2foxglove.ros2bridge/Runtime/Ros2Bridge/Ros2BridgeRuntimeShell.cs");
            Assert.Contains(shellRoot.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition is BinaryExpressionSyntax b
                     && b.IsKind(SyntaxKind.LogicalOrExpression)
                     && b.Left.ToString() == "!enabled"
                     && b.Right.ToString() == "!autoConnect");
            AssertHasStringLiteralContaining(shellRoot, "runtime is not ready");

            var ctxRoot = ParseR2fuCSharp(SamplePath + "/Phase110Ros2ForUnityContext.cs");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<WhileStatementSyntax>(),
                w => w.Condition is BinaryExpressionSyntax b
                     && b.IsKind(SyntaxKind.GreaterThanOrEqualExpression)
                     && b.Left.ToString() == "_pending.Count"
                     && b.Right.ToString() == "MaxPendingCallbacks");
            AssertIdentifier(ctxRoot, "_droppedCallbacks");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<LockStatementSyntax>(), l => l.Expression.ToString() == "_gate");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_disposed" && a.Right.IsKind(SyntaxKind.TrueLiteralExpression));
            AssertGenericInvocation(ctxRoot, "RemoveSubscription", "std_msgs.msg.String");
            AssertGenericInvocation(ctxRoot, "RemovePublisher", "std_msgs.msg.String");
            AssertIdentifier(ctxRoot, "_ownsRos2UnityComponent");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "UnityEngine.Object.Destroy" && i.ArgumentList.Arguments[0].ToString() == "_ros2Unity");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(),
                v => v.Identifier.ValueText == "removeImmediately" && v.Initializer?.Value.IsKind(SyntaxKind.FalseLiteralExpression) == true);
            Assert.Contains(ctxRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "RemoveSubscriptionSafely") && i.ArgumentList.Arguments[0].ToString() == "subscription");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "subscription" && a.Right.ToString() == "_subscription");
            Assert.Contains(ctxRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>(),
                a => a.Left.ToString() == "_subscription" && a.Right.IsKind(SyntaxKind.NullLiteralExpression));

            var smokeRoot = ParseR2fuCSharp(SamplePath + "/Phase110Ros2ForUnityStringSmoke.cs");
            Assert.Contains(smokeRoot.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == "QueueDirectStringReceived");
            Assert.Contains(smokeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "QueueDirectStringReceived");
            AssertInvokedMethod(smokeRoot, "RecordReceived");
            var drainCall = Assert.Single(smokeRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => IsInvokedMethodName(i.Expression, "DrainDirectReceived"));
            var publishCall = Assert.Single(smokeRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => IsInvokedMethodName(i.Expression, "PublishIfDue"));
            Assert.True(drainCall.Span.End < publishCall.SpanStart);
            Assert.Contains(smokeRoot.DescendantNodes().OfType<AttributeSyntax>(),
                a => a.Name.ToString() == "InspectorName"
                     && a.ArgumentList?.Arguments.Count == 1
                     && a.ArgumentList.Arguments[0].Expression is LiteralExpressionSyntax lit
                     && lit.Token.ValueText == "Use Direct Runtime");

            var p106Root = ParseR2fuCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase106Ros2ForUnityAcceptance.cs");
            var p106Class = Assert.Single(p106Root.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "Phase106Ros2ForUnityAcceptance");
            AssertInvokedMethod(Assert.Single(p106Class.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnDisable"), "DisposeRos2Endpoints");
            AssertInvokedMethod(Assert.Single(p106Class.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnDestroy"), "DisposeRos2Endpoints");
            var p106Dispose = Assert.Single(p106Class.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "DisposeRos2Endpoints");
            AssertGenericInvocation(p106Dispose, "RemoveSubscription", "std_msgs.msg.String");
            AssertGenericInvocation(p106Dispose, "RemovePublisher", "std_msgs.msg.String");
            AssertIdentifier(p106Class, "_ownsRos2UnityComponent");

            var p109Root = ParseR2fuCSharp("Unity2Foxglove/Assets/Scripts/ManualAcceptance/Phase109Ros2ForUnityContext.cs");
            AssertIdentifier(p109Root, "MaxPendingCallbacks");
            AssertGenericInvocation(p109Root, "RemovePublisher", "std_msgs.msg.String");
            AssertGenericInvocation(p109Root, "RemoveSubscription", "std_msgs.msg.String");
            AssertIdentifier(p109Root, "_ownsRos2UnityComponent");
        }

        [Fact]
        public void Phase111FVendoredRuntimeAndTimeContracts()
        {
            var r2fuEditorRoot = ParseR2fuCSharp(RuntimeScripts + "/ROS2ForUnity.cs", includeEditor: true);
            var r2fuPlayerRoot = ParseR2fuCSharp(RuntimeScripts + "/ROS2ForUnity.cs", includeEditor: false);
            var r2fuLifecycleEditor = ParseR2fuCSharp(RuntimeScripts + "/Decomposed/ROS2ForUnity/ROS2ForUnity.Lifecycle.cs", includeEditor: true);
            var r2fuLifecyclePlayer = ParseR2fuCSharp(RuntimeScripts + "/Decomposed/ROS2ForUnity/ROS2ForUnity.Lifecycle.cs", includeEditor: false);

            Assert.Contains(r2fuEditorRoot.Usings, u => u.Name.ToString() == "UnityEditor");
            Assert.DoesNotContain(r2fuPlayerRoot.Usings, u => u.Name.ToString() == "UnityEditor");
            Assert.Contains(r2fuEditorRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => IsInvokedMethodName(i.Expression, "FindForAssetPath"));
            Assert.DoesNotContain(r2fuPlayerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => IsInvokedMethodName(i.Expression, "FindForAssetPath"));

            Assert.Contains(r2fuLifecycleEditor.Usings, u => u.Name.ToString() == "UnityEditor");
            Assert.DoesNotContain(r2fuLifecyclePlayer.Usings, u => u.Name.ToString() == "UnityEditor");
            foreach (var editorToken in new[] { "UnityEditor", "EditorApplication", "AssemblyReloadEvents", "PackageInfo", "AssetDatabase" })
                Assert.DoesNotContain(r2fuLifecyclePlayer.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == editorToken);

            Assert.Empty(r2fuEditorRoot.DescendantNodes().OfType<DestructorDeclarationSyntax>());
            Assert.Empty(r2fuLifecycleEditor.DescendantNodes().OfType<DestructorDeclarationSyntax>());
            Assert.Contains(r2fuEditorRoot.DescendantNodes().OfType<EnumDeclarationSyntax>(), e => e.Identifier.ValueText == "LifecycleState");
            Assert.Contains(r2fuEditorRoot.DescendantNodes().OfType<VariableDeclaratorSyntax>(), v => v.Identifier.ValueText == "referenceCount");
            Assert.Contains(r2fuLifecycleEditor.DescendantNodes().OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "AcquireContextOwner");
            Assert.Contains(r2fuLifecycleEditor.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "Dispose" && m.Modifiers.Any(SyntaxKind.PublicKeyword) && m.ReturnType.ToString() == "void");
            Assert.Contains(r2fuLifecycleEditor.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "GC.SuppressFinalize" && i.ArgumentList.Arguments[0].Expression.IsKind(SyntaxKind.ThisExpression));

            var completeShutdown = Assert.Single(r2fuLifecycleEditor.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "CompleteShutdownShared");
            var shutdownLoop = Assert.Single(completeShutdown.Body.Statements.OfType<ForStatementSyntax>());
            var loopBlock = Assert.IsType<BlockSyntax>(shutdownLoop.Statement);
            var stopTry = Assert.Single(loopBlock.Statements.OfType<TryStatementSyntax>(),
                t => t.Block.DescendantNodes().OfType<AssignmentExpressionSyntax>().Any(
                    a => a.Left.ToString() == "executorsStopped"
                         && a.Right is InvocationExpressionSyntax inv
                         && inv.Expression.ToString() == "ROS2UnityComponent.StopAllExecutorsForRosShutdown"));
            var releaseLock = Assert.Single(loopBlock.Statements.OfType<LockStatementSyntax>(),
                l => l.Expression.ToString() == "initMutex"
                     && l.Statement.DescendantNodes().OfType<IfStatementSyntax>().Any(
                         s => s.Condition.ToString() == "executorsStopped"));
            Assert.True(loopBlock.Statements.IndexOf(stopTry) < loopBlock.Statements.IndexOf(releaseLock));
            var nativeGate = Assert.Single(releaseLock.Statement.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString() == "executorsStopped");
            var nativeCall = Assert.Single(completeShutdown.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "CompleteNativeShutdownLocked"));
            Assert.True(nativeGate.Statement.DescendantNodes().OfType<InvocationExpressionSyntax>().Contains(nativeCall),
                "The sole CompleteNativeShutdownLocked() call in CompleteShutdownShared must execute inside if (executorsStopped).");
            Assert.DoesNotContain(completeShutdown.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "TryReleaseNativeContextLocked"));
            var completeNative = Assert.Single(r2fuLifecycleEditor.DescendantNodes().OfType<MethodDeclarationSyntax>(),
                m => m.Identifier.ValueText == "CompleteNativeShutdownLocked");
            AssertInvokedMethod(completeNative, "TryReleaseNativeContextLocked");

            var nodeRoot = ParseR2fuCSharp(RuntimeScripts + "/ROS2Node.cs");
            var nodeClass = Assert.Single(nodeRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "ROS2Node");
            Assert.Contains(nodeClass.BaseList.Types, t => t.Type.ToString() == "IDisposable");
            Assert.Empty(nodeClass.DescendantNodes().OfType<DestructorDeclarationSyntax>());
            Assert.Contains(nodeClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "Ros2cs.TryRemoveNode");
            Assert.Contains(nodeClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "Dispose" && m.Modifiers.Any(SyntaxKind.PublicKeyword) && m.ReturnType.ToString() == "void");
            Assert.Contains(nodeClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "TryDispose" && m.Modifiers.Any(SyntaxKind.PublicKeyword) && m.ReturnType.ToString() == "bool");

            var compRoot = ParseR2fuCSharp(RuntimeScripts + "/ROS2UnityComponent.cs");
            var compClass = Assert.Single(compRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "ROS2UnityComponent");
            AssertIdentifier(compClass, "ROS2ExecutorLifecycle");
            Assert.Contains(compClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnDestroy");
            Assert.DoesNotContain(compClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "OnDisable");
            Assert.Contains(compClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "executor.Stop");
            AssertInvokedMethod(compClass, "DisposeNodes");
            Assert.Contains(compClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CaptureSnapshot");
            Assert.Contains(compClass.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression) && b.Left.ToString() == "snapshotVersion" && b.Right.ToString() == "collectionVersion");
            Assert.Contains(compClass.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(), oc => oc.Type.ToString() == "ROS2ExecutorSnapshot");
            var compExecSet = Assert.Single(compClass.Members.OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "executableActionSet"));
            Assert.True(compExecSet.Modifiers.Any(SyntaxKind.PrivateKeyword));
            Assert.Equal("HashSet<Action>", compExecSet.Declaration.Type.ToString());
            Assert.Contains(compClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "executableActionSet.Add" && i.ArgumentList.Arguments[0].ToString() == "executable");
            Assert.Contains(compClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "executableActionSet.Remove" && i.ArgumentList.Arguments[0].ToString() == "executable");
            Assert.Contains(compClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "StopExecutor" && m.Modifiers.Any(SyntaxKind.PrivateKeyword) && m.ReturnType.ToString() == "bool");
            Assert.Contains(compClass.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == "executor.IsExecutorThread");
            AssertInvokedMethod(compClass, "MarkRuntimeShutdownPendingExecutor");
            AssertInvokedMethod(compClass, "QuarantineNodesAfterExecutorTimeout");
            Assert.Contains(compClass.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "TryDetachRuntimeState")
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].ToString() == "executorStopped"
                     && i.ArgumentList.Arguments[1].RefKindKeyword.IsKind(SyntaxKind.OutKeyword)
                     && i.ArgumentList.Arguments[1].Expression.ToString() == "instance");

            var coreRoot = ParseR2fuCSharp(RuntimeScripts + "/ROS2UnityCore.cs");
            var coreClass = Assert.Single(coreRoot.DescendantNodes().OfType<ClassDeclarationSyntax>(), c => c.Identifier.ValueText == "ROS2UnityCore");
            Assert.Contains(coreClass.BaseList.Types, t => t.Type.ToString() == "IDisposable");
            AssertIdentifier(coreClass, "ROS2ExecutorLifecycle");
            Assert.Contains(coreClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "executor.DisposeLifecycle");
            Assert.Contains(coreClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "CaptureSnapshot");
            Assert.Contains(coreClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "SnapshotFinished");
            Assert.Contains(coreClass.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.NotEqualsExpression) && b.Left.ToString() == "snapshotVersion" && b.Right.ToString() == "collectionVersion");
            Assert.Contains(coreClass.DescendantNodes().OfType<ObjectCreationExpressionSyntax>(), oc => oc.Type.ToString() == "ROS2ExecutorSnapshot");
            var coreExecSet = Assert.Single(coreClass.Members.OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "executableActionSet"));
            Assert.True(coreExecSet.Modifiers.Any(SyntaxKind.PrivateKeyword));
            Assert.Equal("HashSet<Action>", coreExecSet.Declaration.Type.ToString());
            Assert.Contains(coreClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "executableActionSet.Add" && i.ArgumentList.Arguments[0].ToString() == "executable");
            Assert.Contains(coreClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "executableActionSet.Remove" && i.ArgumentList.Arguments[0].ToString() == "executable");
            Assert.Contains(coreClass.Members.OfType<MethodDeclarationSyntax>(), m => m.Identifier.ValueText == "StopExecutor" && m.Modifiers.Any(SyntaxKind.PrivateKeyword) && m.ReturnType.ToString() == "bool");
            Assert.Contains(coreClass.DescendantNodes().OfType<MemberAccessExpressionSyntax>(), ma => ma.ToString() == "lifecycle.IsExecutorThread");
            Assert.Contains(coreClass.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => i.Expression.ToString() == "lifecycle.Stop");
            AssertInvokedMethod(coreClass, "QuarantineNodesAfterExecutorTimeout");
            Assert.Contains(coreClass.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => IsInvokedMethodName(i.Expression, "TryDetachRuntimeState")
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].ToString() == "executorStopped"
                     && i.ArgumentList.Arguments[1].RefKindKeyword.IsKind(SyntaxKind.OutKeyword)
                     && i.ArgumentList.Arguments[1].Expression.ToString() == "instance");
            Assert.Contains(coreClass.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Monitor.Enter"
                     && i.ArgumentList.Arguments.Count == 2
                     && i.ArgumentList.Arguments[0].ToString() == "mutex"
                     && i.ArgumentList.Arguments[1].RefKindKeyword.IsKind(SyntaxKind.RefKeyword)
                     && i.ArgumentList.Arguments[1].Expression.ToString() == "lockTaken");
            Assert.Contains(coreClass.DescendantNodes().OfType<IfStatementSyntax>(), s => s.Condition.ToString() == "lockTaken");
            var cachedOk = Assert.Single(coreClass.Members.OfType<FieldDeclarationSyntax>(), f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "cachedOk"));
            Assert.DoesNotContain(cachedOk.Modifiers, m => m.IsKind(SyntaxKind.VolatileKeyword));

            var dotnetTimeRoot = ParseR2fuCSharp(RuntimeScripts + "/Time/DotnetTimeSource.cs");
            Assert.Contains(dotnetTimeRoot.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.DivideExpression) && b.Right.ToString().Contains("Stopwatch.Frequency", StringComparison.Ordinal));

            var timeUtilsRoot = ParseR2fuCSharp(RuntimeScripts + "/Time/TimeUtils.cs");
            Assert.Contains(timeUtilsRoot.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => i.Expression.ToString() == "Math.Floor" && i.ArgumentList.Arguments[0].ToString() == "secondsIn");
            AssertIdentifier(timeUtilsRoot, "fractionalSeconds");
            Assert.Contains(timeUtilsRoot.DescendantNodes().OfType<BinaryExpressionSyntax>(),
                b => b.IsKind(SyntaxKind.GreaterThanOrEqualExpression)
                     && b.Left.ToString() == "wholeNanoseconds"
                     && b.Right.ToString() == "NanosecondsPerSecond");
            Assert.DoesNotContain(timeUtilsRoot.DescendantNodes().OfType<CastExpressionSyntax>(),
                c => c.Type.ToString() == "uint" && c.Expression.ToString().Contains("nanosec %", StringComparison.Ordinal));

            var sensorRoot = ParseR2fuCSharp(RuntimeScripts + "/Sensor.cs");
            Assert.Contains(sensorRoot.DescendantNodes().OfType<IfStatementSyntax>(),
                s => s.Condition.ToString().Contains("readings == null || !publishing || publisherOwnership == null", StringComparison.Ordinal));
            Assert.DoesNotContain(sensorRoot.DescendantTokens(), t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == "clockSubscriber");

            foreach (var example in new[] { "ROS2TalkerExample.cs", "ROS2ListenerExample.cs", "ROS2ClientExample.cs", "ROS2ServiceExample.cs", "ROS2PerformanceTest.cs", "PostInstall.cs" })
            {
                var fullPath = Path.Combine(TestSources.RepoRoot, (RuntimeScripts + "/" + example).Replace('/', Path.DirectorySeparatorChar));
                Assert.False(File.Exists(fullPath), "Leaky upstream example must not ship: " + example);
            }
        }

        [Fact]
        public void Phase111FProjectWiringContract()
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, "Packages/dev.unity2foxglove.sdk/Tests/Runtime/FoxgloveSdk.Tests.csproj".Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath));
            var doc = XDocument.Load(fullPath);
            Assert.Contains(doc.Descendants().Where(e => e.Name.LocalName == "Compile"),
                e => e.Attribute("Include")?.Value == "Phase111FValidation.cs");
            AssertPythonRegressionPinnedAndRegistered(ScriptContractTestPath, ScriptContractTestModule, ScriptContractTestSha256);
        }

        private static void AssertPythonRegressionPinnedAndRegistered(string relativePath, string moduleName, string expectedLfSha256)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing pinned Python regression test: " + relativePath);
            var raw = File.ReadAllBytes(fullPath);
            var normalized = new List<byte>(raw.Length);
            for (var i = 0; i < raw.Length; i++)
            {
                if (raw[i] == '\r' && i + 1 < raw.Length && raw[i + 1] == '\n')
                    continue;
                normalized.Add(raw[i]);
            }
            using var sha = SHA256.Create();
            var actual = BitConverter.ToString(sha.ComputeHash(normalized.ToArray())).Replace("-", string.Empty).ToLowerInvariant();
            Assert.Equal(expectedLfSha256, actual);

            var invPath = Path.Combine(TestSources.RepoRoot, "Scripts", "release", "regression_inventory.py");
            Assert.True(File.Exists(invPath), "Missing regression inventory file.");
            var inPortableLane = false;
            var registered = false;
            var expectedEntry = "\"" + moduleName + "\",";
            foreach (var rawLine in File.ReadAllLines(invPath))
            {
                var trimmed = rawLine.Trim();
                if (trimmed == "\"portable-regression-tooling\": (")
                {
                    inPortableLane = true;
                    continue;
                }
                if (!inPortableLane)
                    continue;
                if (trimmed == "),")
                    break;
                if (trimmed == expectedEntry)
                    registered = true;
            }
            Assert.True(registered, $"Module {moduleName} must remain registered in portable-regression-tooling lane.");
        }

        private static CompilationUnitSyntax ParseR2fuCSharp(string relativePath, bool includeEditor = true)
        {
            var fullPath = Path.Combine(TestSources.RepoRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(fullPath), "Missing expected file: " + relativePath);
            var symbols = includeEditor
                ? new[] { "UNITY_5_3_OR_NEWER", "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" }
                : new[] { "UNITY_5_3_OR_NEWER", "UNITY_STANDALONE_WIN", "UNITY2FOXGLOVE_ROS2_FOR_UNITY" };
            var options = new CSharpParseOptions(preprocessorSymbols: symbols);
            return CSharpSyntaxTree.ParseText(File.ReadAllText(fullPath), options).GetCompilationUnitRoot();
        }

        private static void AssertGenericInvocation(SyntaxNode root, string methodName, string genericArg)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(),
                i => ExtractGenericName(i.Expression) is GenericNameSyntax g
                     && g.Identifier.ValueText == methodName
                     && g.TypeArgumentList.Arguments.Count == 1
                     && g.TypeArgumentList.Arguments[0].ToString() == genericArg);

        private static GenericNameSyntax ExtractGenericName(ExpressionSyntax expr) => expr switch
        {
            GenericNameSyntax gen => gen,
            MemberAccessExpressionSyntax ma => ma.Name as GenericNameSyntax,
            MemberBindingExpressionSyntax mb => mb.Name as GenericNameSyntax,
            _ => null
        };

        private static void AssertInvokedMethod(SyntaxNode root, string methodName)
            => Assert.Contains(root.DescendantNodes().OfType<InvocationExpressionSyntax>(), i => IsInvokedMethodName(i.Expression, methodName));

        private static void AssertIdentifier(SyntaxNode root, string name)
            => Assert.Contains(root.DescendantNodes().OfType<IdentifierNameSyntax>(), id => id.Identifier.ValueText == name);

        private static void AssertHasStringLiteralContaining(SyntaxNode root, string expected)
            => Assert.Contains(root.DescendantNodes().OfType<LiteralExpressionSyntax>(),
                l => l.IsKind(SyntaxKind.StringLiteralExpression) && l.Token.ValueText.Contains(expected, StringComparison.Ordinal));

        private static bool IsInvokedMethodName(ExpressionSyntax expr, string expected) => expr switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText == expected,
            GenericNameSyntax gen => gen.Identifier.ValueText == expected,
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.ValueText == expected,
            MemberBindingExpressionSyntax mb => mb.Name.Identifier.ValueText == expected,
            _ => false
        };
    }
}
