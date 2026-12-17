// Copyright (c) 2026 Jianbin Liu and Unity2Foxglove contributors.
// SPDX-License-Identifier: Apache-2.0
//
// Module: Tests/Unit
// Purpose: Phase 173-087 Unity review regression checks.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Unity.FoxgloveSDK.Transport;
using Xunit;

namespace Unity.FoxgloveSDK.UnitTests.Harness
{

    [Trait("Phase", "173-087")]
    [Trait("Domain", "UnityReview")]
    public sealed partial class Phase173087ReviewTests
    {
        [Fact]
        public void ManagedWebSocketRedactUrlUsesCachedRegex()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/Transport/WebSocket/ManagedWebSocketOptions.cs");

            Assert.Equal(
                "wss://127.0.0.1:8765?token=REDACTED&foo=bar",
                ManagedWebSocketOptions.RedactUrl("wss://127.0.0.1:8765?token=secret&foo=bar"));
            Assert.Contains("private static readonly Regex TokenRedactRegex", source, StringComparison.Ordinal);
            Assert.Contains("return TokenRedactRegex.Replace(url, \"$1REDACTED\");", source, StringComparison.Ordinal);
            Assert.DoesNotContain("return Regex.Replace(", source, StringComparison.Ordinal);
        }

        [Fact]
        public void Ros2TimeSourcesThrottleUnavailableWarningsAcrossRuntimePackages()
        {
            AssertRos2WarningThrottle("Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/Runtime/Ros2ForUnity/Scripts/Time/ROS2ScalableTimeSource.cs");
            AssertRos2WarningThrottle("Packages/dev.unity2foxglove.ros2forunity.runtime.humble.win64/Runtime/Ros2ForUnity/Scripts/Time/ROS2TimeSource.cs");
            AssertRos2WarningThrottle("Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Time/ROS2ScalableTimeSource.cs");
            AssertRos2WarningThrottle("Packages/dev.unity2foxglove.ros2forunity.runtime.jazzy.win64/Runtime/Ros2ForUnity/Scripts/Time/ROS2TimeSource.cs");
            AssertRos2WarningThrottle("Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/Time/ROS2ScalableTimeSource.cs");
            AssertRos2WarningThrottle("Packages/dev.unity2foxglove.ros2forunity.runtime.lyrical.win64/Runtime/Ros2ForUnity/Scripts/Time/ROS2TimeSource.cs");
        }

        [Fact]
        public void SamplesDocumentKeepsBridgeOutOfCoreAndSequentialHeadings()
        {
            var doc = TestSources.Text("Packages/dev.unity2foxglove.sdk/Documentation~/en/03_Samples_and_Demo_Project.md");

            Assert.DoesNotContain("## 5. ROS2 Bridge Sample", doc, StringComparison.Ordinal);
            Assert.Contains("## 5. Repository Demo Project", doc, StringComparison.Ordinal);
            Assert.Contains("## 6. Sample Promotion Rule", doc, StringComparison.Ordinal);
        }

        [Fact]
        public void ReplayPendingQueueExposesTestOnlyDebugHeadIndexWithoutReflection()
        {
            var queueSource = TestSources.Text("Packages/dev.unity2foxglove.sdk/Runtime/IO/Mcap/Replay/McapReplayPendingQueue.cs");
            var testSource = TestSources.Text("Packages/dev.unity2foxglove.sdk/Tests/Unit/Replay/McapReplayHelperExtractionTests.cs");

            Assert.Contains("internal int DebugHeadIndex => _headIndex;", queueSource, StringComparison.Ordinal);
            Assert.DoesNotContain("BindingFlags", testSource, StringComparison.Ordinal);
            Assert.DoesNotContain("GetField(", testSource, StringComparison.Ordinal);
            Assert.Contains("queue.DebugHeadIndex", testSource, StringComparison.Ordinal);
        }

        [Fact]
        public void McapDirectMessageTestsDisposeReaderAndUseValueAssertions()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Tests/Unit/Mcap/McapDirectMessageRecordsTests.cs");

            Assert.DoesNotContain("\n            var reader = new McapReader(ms);", source, StringComparison.Ordinal);
            Assert.Contains("using var reader = new McapReader(ms);", source, StringComparison.Ordinal);
            Assert.DoesNotContain("Assert.True(summary.Statistics.MessageCount ==", source, StringComparison.Ordinal);
            Assert.Contains("Assert.Equal(20UL, summary.Statistics.MessageCount);", source, StringComparison.Ordinal);
        }

        [Fact]
        public void EditorCompileSymbolEntryPointUsesSafeWrapper()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeDefineInstaller.cs");
            var method = TestSources.ExtractMethod(source, "public static void ReconcileCompileSymbolForEditor()");

            Assert.Contains("ReconcileCompileSymbolSafely();", method, StringComparison.Ordinal);
            Assert.DoesNotContain("ReconcileCompileSymbol();", method, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void StandaloneDistroComesFromPackagedMetadataAndRequiresProcessOwnership(string distro)
        {
            var host = CompilePackagedContext(distro);
            var runtime = host.GetType("ROS2.ROS2ForUnity", true);
            var environment = host.GetType("ROS2.Environment", true);
            var set = environment.GetMethod("SetEnvironmentVariable").CreateDelegate<Action<string, string>>();
            var get = environment.GetMethod("GetEnvironmentVariable").CreateDelegate<Func<string, string>>();
            var inits = host.GetType("ROS2.Ros2cs", true).GetField("Initializations");
            const string marker = "R2FU_STANDALONE_ROS_DISTRO_OWNER_PID";
            using (var first = (IDisposable)Activator.CreateInstance(runtime, true))
                Assert.Equal(distro, get("ROS_DISTRO"));
            var owner = get(marker);
            Assert.Equal(System.Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture), owner);
            using (var restart = (IDisposable)Activator.CreateInstance(runtime, true))
                Assert.True((bool)runtime.GetMethod("Ok").Invoke(restart, null));

            foreach (var pair in new[] { (distro, (string)null), (distro, "0"), (distro == "humble" ? "jazzy" : "humble", owner) })
            {
                set("ROS_DISTRO", pair.Item1);
                set(marker, pair.Item2);
                var error = Assert.Throws<TargetInvocationException>(() => Activator.CreateInstance(runtime, true));
                Assert.IsType<InvalidOperationException>(error.InnerException);
                Assert.Equal(2, (int)inits.GetValue(null));
                Assert.Equal(pair.Item1, get("ROS_DISTRO"));
                Assert.Equal(pair.Item2, get(marker));
            }
        }

        [Fact]
        public void RuntimeOwnersPruneDirectlyDisposedNodeFacadesByStableIdentity()
        {
            foreach (var distro in RuntimeDistros)
            {
                var nodeRoot = CSharpSyntaxTree.ParseText(RuntimeSource(distro, "ROS2Node.cs")).GetRoot();
                Assert.True(nodeRoot.DescendantNodes().OfType<PropertyDeclarationSyntax>()
                    .Any(p => p.Identifier.ValueText == "NativeNode"
                        && p.Modifiers.Any(m => m.IsKind(SyntaxKind.InternalKeyword))
                        && p.Type.ToString() == "INode"
                        && p.AccessorList != null
                        && p.AccessorList.Accessors.Count == 1
                        && p.AccessorList.Accessors[0].IsKind(SyntaxKind.GetAccessorDeclaration)));
                Assert.True(nodeRoot.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .Any(a => SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("NativeNode"))
                        && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("node"))));

                foreach (var ownerFile in new[] { "ROS2UnityCore.cs", "ROS2UnityComponent.cs" })
                {
                    var ownerRoot = CSharpSyntaxTree.ParseText(RuntimeSource(distro, ownerFile)).GetRoot();
                    var pruneMethod = ownerRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                        .Single(m => m.Identifier.ValueText == "PruneDisposedNodesLocked");

                    Assert.True(ownerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("ros2csNodes.Add(node.NativeNode)"))));
                    Assert.True(ownerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("ros2csNodes.Remove(node.NativeNode)"))));
                    Assert.True(ownerRoot.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("PruneDisposedNodesLocked()"))));
                    Assert.True(pruneMethod.DescendantNodes().OfType<LocalDeclarationStatementSyntax>()
                        .Any(loc => loc.Declaration.Type.ToString() == "ROS2Node"
                            && loc.Declaration.Variables.Any(v => v.Identifier.ValueText == "candidate"
                                && v.Initializer != null
                                && SyntaxFactory.AreEquivalent(v.Initializer.Value, SyntaxFactory.ParseExpression("nodes[index]")))));
                    Assert.True(pruneMethod.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
                        .Any(m => SyntaxFactory.AreEquivalent(m, SyntaxFactory.ParseExpression("candidate.IsDisposed"))));
                    Assert.True(pruneMethod.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("ros2csNodes.RemoveAt(index)"))));
                }
            }
        }

        [Fact]
        public void RuntimeTimeoutsRetainNativeOwnersUntilExecutorStops()
        {
            foreach (var distro in RuntimeDistros)
            {
                var core = RuntimeSource(distro, "ROS2UnityCore.cs");
                AssertTimeoutRetainsOwner(core, "public void Dispose()");

                var component = RuntimeSource(distro, "ROS2UnityComponent.cs");
                var componentRoot = CSharpSyntaxTree.ParseText(component).GetRoot();
                Assert.True(componentRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Any(m => m.Identifier.ValueText == "StopExecutor"
                        && m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PrivateKeyword))
                        && m.ReturnType.ToString() == "bool"
                        && m.ParameterList.Parameters.Count == 0));
                AssertTimeoutRetainsOwner(component, "private void Shutdown()");

                var shutdown = componentRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Single(m => m.Identifier.ValueText == "Shutdown" && m.ParameterList.Parameters.Count == 0);
                Assert.True(shutdown.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(c => SyntaxFactory.AreEquivalent(
                        c,
                        SyntaxFactory.ParseExpression("Interlocked.CompareExchange(ref shutdownInProgress, 1, 0)"))));
                Assert.True(shutdown.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(c => SyntaxFactory.AreEquivalent(
                        c,
                        SyntaxFactory.ParseExpression("Volatile.Write(ref shutdownInProgress, 0)"))));
                Assert.False(shutdown.DescendantNodes().OfType<BinaryExpressionSyntax>()
                    .Any(b => SyntaxFactory.AreEquivalent(
                        b,
                        SyntaxFactory.ParseExpression("disposed || shutdownRequested"))));

                var executorFailure = shutdown.DescendantNodes().OfType<IfStatementSyntax>()
                    .FirstOrDefault(branch => SyntaxFactory.AreEquivalent(
                        branch.Condition,
                        SyntaxFactory.ParseExpression("!executorStopped")));
                var disposeFailure = shutdown.DescendantNodes().OfType<IfStatementSyntax>()
                    .FirstOrDefault(branch => executorFailure != null
                        && branch.SpanStart > executorFailure.SpanStart
                        && SyntaxFactory.AreEquivalent(
                            branch.Condition,
                            SyntaxFactory.ParseExpression("!DisposeNodes()")));
                Assert.NotNull(executorFailure);
                Assert.NotNull(disposeFailure);
                var pendingCalls = shutdown.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Where(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("MarkRuntimeShutdownPendingExecutor()")))
                    .ToArray();
                Assert.True(pendingCalls.Any(c => c.SpanStart > executorFailure.SpanStart && c.SpanStart < disposeFailure.SpanStart));
                Assert.True(pendingCalls.Any(c => c.SpanStart > disposeFailure.SpanStart));

                var stopAll = componentRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Single(m => m.Identifier.ValueText == "StopAllExecutorsForRosShutdown");
                Assert.True(stopAll.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(c => GetReviewInvokedMethodName(c) == "StopForRosShutdown"));
                Assert.True(stopAll.DescendantNodes().OfType<ReturnStatementSyntax>()
                    .Any(r => r.Expression != null && SyntaxFactory.AreEquivalent(r.Expression, SyntaxFactory.ParseExpression("allStopped"))));

                var stopForRosShutdown = componentRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Single(m => m.Identifier.ValueText == "StopForRosShutdown");
                var stopInvocations = stopForRosShutdown.DescendantNodes().OfType<InvocationExpressionSyntax>().ToArray();
                var stopCall = stopInvocations.FirstOrDefault(c => GetReviewInvokedMethodName(c) == "StopExecutor");
                var pendingCall = stopInvocations.FirstOrDefault(c => stopCall != null && c.SpanStart > stopCall.SpanStart && GetReviewInvokedMethodName(c) == "MarkRuntimeShutdownPendingExecutor");
                var disposeCall = stopInvocations.FirstOrDefault(c => GetReviewInvokedMethodName(c) == "DisposeNodes");
                var detachCall = stopInvocations.FirstOrDefault(c => GetReviewInvokedMethodName(c) == "TryDetachRuntimeState");
                var destroyCall = stopInvocations.FirstOrDefault(c => GetReviewInvokedMethodName(c) == "DestroyROS2ForUnity");
                Assert.NotNull(stopCall);
                Assert.NotNull(pendingCall);
                Assert.NotNull(disposeCall);
                Assert.NotNull(detachCall);
                Assert.NotNull(destroyCall);
                Assert.True(pendingCall.SpanStart > stopCall.SpanStart);
                Assert.True(disposeCall.SpanStart > stopCall.SpanStart);
                Assert.True(detachCall.SpanStart > disposeCall.SpanStart);
                Assert.True(destroyCall.SpanStart > detachCall.SpanStart);

                var pendingMethod = componentRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Single(m => m.Identifier.ValueText == "MarkRuntimeShutdownPendingExecutor");
                var pendingAssignments = pendingMethod.DescendantNodes().OfType<AssignmentExpressionSyntax>().ToArray();
                Assert.True(pendingAssignments.Any(a =>
                    SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("shutdownRequested"))
                    && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("true"))));
                Assert.True(pendingAssignments.Any(a =>
                    SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("runtimeShutdownRequested"))
                    && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("true"))));
                Assert.False(pendingAssignments.Any(a =>
                    SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("ros2forUnity"))
                    && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("null"))));
            }
        }

        private static string GetReviewInvokedMethodName(InvocationExpressionSyntax call)
            => call.Expression switch
            {
                SimpleNameSyntax simple => simple.Identifier.ValueText,
                MemberAccessExpressionSyntax member => member.Name.Identifier.ValueText,
                MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
                _ => string.Empty
            };

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void RuntimeStartExecutorRestoresStateWhenThreadStartFails(string distro)
        {
            var assembly = CompilePackagedRuntimeProbe("ExecutorStart_" + distro, RuntimeSource(distro, "ROS2ExecutorLifecycle.cs"), PackagedR2fuProbeSources.ExecutorStart);
            var probe = assembly.GetType("ROS2.ExecutorStartProbe", true);
            var start = probe.GetMethod("TryStartingExecutor").CreateDelegate<Action>();
            var running = probe.GetProperty("IsRunning");
            Assert.Throws<InvalidOperationException>(start);
            Assert.False((bool)running.GetValue(null));
            start();
            Assert.True((bool)running.GetValue(null));
            start();
            Assert.Equal(2, probe.GetProperty("Starts").GetValue(null));
            Assert.True((bool)probe.GetMethod("StopExecutor").Invoke(null, null));
            Assert.False((bool)running.GetValue(null));
        }
    }
}
