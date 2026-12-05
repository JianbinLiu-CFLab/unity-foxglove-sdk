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

        private delegate bool ReadPackagedRosClock(out int seconds, out uint nanoseconds);

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void Ros2TimeSourcesThrottleUnavailableWarningsAcrossRuntimePackages(string distro)
        {
            var assembly = CompilePackagedRosClocks(distro);
            var available = assembly.GetType("ROS2.Ros2cs", true).GetField("Available");
            var warnings = assembly.GetType("UnityEngine.Debug", true).GetField("Warnings");
            foreach (var name in new[] { "ROS2TimeSource", "ROS2ScalableTimeSource" })
            {
                var type = assembly.GetType("ROS2." + name, true);
                using var clock = (IDisposable)Activator.CreateInstance(type);
                var read = type.GetMethod("GetTime").CreateDelegate<ReadPackagedRosClock>(clock);
                var initialWarnings = (int)warnings.GetValue(null);
                available.SetValue(null, false);
                Assert.False(read(out var seconds, out var nanos));
                Assert.Equal((0, 0u), (seconds, nanos));
                Assert.False(read(out _, out _));
                Assert.Equal(initialWarnings + 1, (int)warnings.GetValue(null));
                available.SetValue(null, true);
                Assert.True(read(out seconds, out nanos));
                Assert.Equal((1700000000, 123456789u), (seconds, nanos));
                available.SetValue(null, false);
                Assert.False(read(out _, out _));
                Assert.False(read(out _, out _));
                Assert.Equal(initialWarnings + 2, (int)warnings.GetValue(null));
            }
        }

        internal static Assembly CompilePackagedRosClocks(string distro)
        {
            const string clockHost = @"
namespace UnityEngine {
    public static class Time { public static float timeScale = 1f; public static double timeAsDouble; }
    public static class Debug {
        public static int Warnings;
        public static void Log(string text) {}
        public static void LogWarning(string text) => System.Threading.Interlocked.Increment(ref Warnings);
    }
}
namespace ROS2 {
    public static class Ros2cs { public static bool Available; public static bool Ok() => Available; }
    public struct RosTime { public int sec; public uint nanosec; public double Seconds => sec + nanosec * 1e-9; }
    public class Clock : System.IDisposable {
        public static int Releases;
        public static System.Action BeforeRead;
        public RosTime Now { get { BeforeRead?.Invoke(); return new RosTime { sec = 1700000000, nanosec = 123456789 }; } }
        public void Dispose() => Releases++;
    }
}";
            var sources = new[] { "ROS2TimeSource.cs", "ROS2ScalableTimeSource.cs", "ITimeSource.cs", "TimeUtils.cs" }
                .Select(name => RuntimeSource(distro, "Time/" + name)).Append(clockHost);
            var compilation = CSharpCompilation.Create("RosClockProbe_" + distro,
                sources.Select(source => CSharpSyntaxTree.ParseText(source)), TrustedPlatformReferences(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var image = new MemoryStream();
            var emitted = compilation.Emit(image);
            Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
            return Assembly.Load(image.ToArray());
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

        [Fact]
        public void TopicMetadataEmitterDocumentsProcessLifetimeSha256()
        {
            var source = TestSources.Text("Packages/dev.unity2foxglove.sdk/Editor/Shared/FoxgloveSourceEmitter/TopicMetadataEmitter.cs");

            Assert.Contains("Process-lifetime generator helper", source, StringComparison.Ordinal);
            Assert.Contains("SHA256.HashData", source, StringComparison.Ordinal);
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
                var node = RuntimeSource(distro, "ROS2Node.cs");
                Assert.Contains("internal INode NativeNode { get; }", node, StringComparison.Ordinal);
                Assert.Contains("NativeNode = node;", node, StringComparison.Ordinal);

                foreach (var ownerFile in new[] { "ROS2UnityCore.cs", "ROS2UnityComponent.cs" })
                {
                    var owner = RuntimeSource(distro, ownerFile);
                    var prune = TestSources.ExtractMethod(owner, "private void PruneDisposedNodesLocked()");

                    Assert.Contains("ros2csNodes.Add(node.NativeNode);", owner, StringComparison.Ordinal);
                    Assert.Contains("ros2csNodes.Remove(node.NativeNode)", owner, StringComparison.Ordinal);
                    Assert.Contains("PruneDisposedNodesLocked();", owner, StringComparison.Ordinal);
                    Assert.Contains("ROS2Node candidate = nodes[index];", prune, StringComparison.Ordinal);
                    Assert.Contains("candidate.IsDisposed", prune, StringComparison.Ordinal);
                    Assert.Contains("ros2csNodes.RemoveAt(index);", prune, StringComparison.Ordinal);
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
                Assert.Contains("private bool StopExecutor()", component, StringComparison.Ordinal);
                AssertTimeoutRetainsOwner(component, "private void Shutdown()");

                var shutdown = TestSources.ExtractMethod(
                    component,
                    "private void Shutdown()");
                Assert.Contains(
                    "Interlocked.CompareExchange(ref shutdownInProgress, 1, 0)",
                    shutdown,
                    StringComparison.Ordinal);
                Assert.Contains(
                    "Volatile.Write(ref shutdownInProgress, 0);",
                    shutdown,
                    StringComparison.Ordinal);
                Assert.DoesNotContain(
                    "disposed || shutdownRequested",
                    shutdown,
                    StringComparison.Ordinal);

                var executorFailure = shutdown.IndexOf(
                    "if (!executorStopped)",
                    StringComparison.Ordinal);
                var disposeFailure = shutdown.IndexOf(
                    "if (!DisposeNodes())",
                    executorFailure,
                    StringComparison.Ordinal);
                var executorRetry = shutdown.IndexOf(
                    "MarkRuntimeShutdownPendingExecutor();",
                    executorFailure,
                    StringComparison.Ordinal);
                var disposeRetry = shutdown.IndexOf(
                    "MarkRuntimeShutdownPendingExecutor();",
                    disposeFailure,
                    StringComparison.Ordinal);
                Assert.True(executorFailure >= 0);
                Assert.True(disposeFailure > executorFailure);
                Assert.True(executorRetry > executorFailure && executorRetry < disposeFailure);
                Assert.True(disposeRetry > disposeFailure);

                var stopAll = TestSources.ExtractMethod(
                    component,
                    "public static bool StopAllExecutorsForRosShutdown()");
                Assert.Contains("StopForRosShutdown()", stopAll, StringComparison.Ordinal);
                Assert.Contains("return allStopped;", stopAll, StringComparison.Ordinal);

                var stopForRosShutdown = TestSources.ExtractMethod(
                    component,
                    "private bool StopForRosShutdown()");
                var stop = stopForRosShutdown.IndexOf("StopExecutor()", StringComparison.Ordinal);
                var pending = stopForRosShutdown.IndexOf(
                    "MarkRuntimeShutdownPendingExecutor()",
                    stop,
                    StringComparison.Ordinal);
                var dispose = stopForRosShutdown.IndexOf("DisposeNodes()", StringComparison.Ordinal);
                var detach = stopForRosShutdown.IndexOf("TryDetachRuntimeState", StringComparison.Ordinal);
                var destroy = stopForRosShutdown.IndexOf("DestroyROS2ForUnity()", StringComparison.Ordinal);
                Assert.True(stop >= 0);
                Assert.True(pending > stop);
                Assert.True(dispose > stop);
                Assert.True(detach > dispose);
                Assert.True(destroy > detach);

                var pendingMethod = TestSources.ExtractMethod(
                    component,
                    "private void MarkRuntimeShutdownPendingExecutor()");
                Assert.Contains(
                    "shutdownRequested = true;",
                    pendingMethod,
                    StringComparison.Ordinal);
                Assert.Contains(
                    "runtimeShutdownRequested = true;",
                    pendingMethod,
                    StringComparison.Ordinal);
                Assert.DoesNotContain(
                    "ros2forUnity = null",
                    pendingMethod,
                    StringComparison.Ordinal);
            }
        }

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void RuntimeStartExecutorRestoresStateWhenThreadStartFails(string distro)
        {
            const string fixture = @"
using System;
using System.Collections.Generic;
namespace ROS2 {
    internal interface INode {}
    internal static class Ros2cs { internal static void SpinOnce(List<INode> nodes, double seconds) {} }
    internal class Thread {
        internal static int Starts;
        internal static Thread CurrentThread => null;
        internal Thread(Action action) {}
        internal bool IsBackground { get; set; }
        internal void Start() { if (++Starts == 1) throw new InvalidOperationException(""injected start failure""); }
        internal bool Join(TimeSpan duration) => true;
        internal static void Sleep(int milliseconds) {}
    }
    public static class ExecutorStartProbe {
        private static readonly ROS2ExecutorLifecycle executor = new ROS2ExecutorLifecycle(
            () => null, () => {}, () => {}, e => {}, 1, 0);
        public static void TryStartingExecutor() => executor.Start();
        public static bool IsRunning => executor.IsRunning;
        public static int Starts => Thread.Starts;
        public static bool StopExecutor() => executor.Stop();
    }
}";
            var assembly = CompilePackagedRuntimeProbe("ExecutorStart_" + distro, RuntimeSource(distro, "ROS2ExecutorLifecycle.cs"), fixture);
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
