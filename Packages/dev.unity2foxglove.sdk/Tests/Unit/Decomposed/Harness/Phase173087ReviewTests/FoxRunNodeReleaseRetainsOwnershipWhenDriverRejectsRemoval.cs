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



public sealed partial class Phase173087ReviewTests
    {
        [Fact]
        public void FoxRunNodeReleaseRetainsOwnershipWhenDriverRejectsRemoval()
        {
            var source = TestSources.Text(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/Ros2ForUnityFoxRunInboundBackend.cs");
            Assert.Contains("bool ReleaseNode();", source, StringComparison.Ordinal);
            Assert.Contains("_nodeReleaseInProgress", source, StringComparison.Ordinal);
            Assert.Contains("released = _driver.ReleaseNode()", source, StringComparison.Ordinal);
            Assert.Contains("if (released)", source, StringComparison.Ordinal);
            Assert.Contains("CompareExchange(ref _node, null, node)", source, StringComparison.Ordinal);
            Assert.Contains("TryRemoveNode", source, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void PackagedContextValidatesRmwBeforeInitAndRollsBackARejectedNativeResult(string distro)
        {
            var host = CompilePackagedContext(distro);
            var runtime = host.GetType("ROS2.ROS2ForUnity", true);
            var native = host.GetType("ROS2.Ros2cs", true);
            var calls = native.GetField("Initializations");
            var releases = native.GetField("Releases");
            var report = native.GetField("Reported");
            var environment = host.GetType("ROS2.Environment", true);
            var set = environment.GetMethod("SetEnvironmentVariable").CreateDelegate<Action<string, string>>();
            var get = environment.GetMethod("GetEnvironmentVariable").CreateDelegate<Func<string, string>>();
            var acquire = new Func<IDisposable>(() => (IDisposable)Activator.CreateInstance(runtime, true));
            const string fast = "rmw_fastrtps_cpp";
            const string zenoh = "rmw_zenoh_cpp";
            const string key = "RMW_IMPLEMENTATION";

            foreach (var invalid in distro == "lyrical" ? new[] { "rmw_other" } : new[] { "rmw_other", zenoh })
            {
                set(key, invalid);
                var error = Assert.Throws<TargetInvocationException>(() => { using var context = acquire(); });
                Assert.Contains("standalone package only includes", error.InnerException.Message, StringComparison.Ordinal);
                Assert.Contains(invalid, error.InnerException.Message, StringComparison.Ordinal);
                Assert.Equal(invalid, get(key));
                Assert.Equal(0, (int)calls.GetValue(null));
                Assert.Equal(0, (int)releases.GetValue(null));
            }

            set(key, null);
            report.SetValue(null, "rmw_unbundled_report");
            var rejected = Assert.Throws<TargetInvocationException>(() => { using var context = acquire(); });
            Assert.Contains("rmw_unbundled_report", rejected.InnerException.Message, StringComparison.Ordinal);
            Assert.Equal(1, (int)calls.GetValue(null));
            Assert.Equal(1, (int)releases.GetValue(null));
            Assert.False((bool)native.GetMethod("Ok").Invoke(null, null));
            report.SetValue(null, null);
            foreach (var selected in distro == "lyrical" ? new[] { null, fast, zenoh } : new[] { null, fast })
            {
                set(key, selected);
                using (acquire())
                {
                    Assert.Equal(selected ?? fast, get(key));
                    Assert.True((bool)native.GetMethod("Ok").Invoke(null, null));
                }
                Assert.Equal((int)calls.GetValue(null), (int)releases.GetValue(null));
            }
        }

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void ExternalMiddlewareIsPreservedForSourcedContexts(string distro)
        {
            var host = CompilePackagedContext(distro);
            var assets = host.GetType("UnityEngine.Application", true).GetField("streamingAssetsPath");
            var packaged = Path.Combine((string)assets.GetValue(null), "Ros2ForUnity");
            var scratch = Directory.CreateTempSubdirectory("r2fu-sourced-");
            try
            {
                var layout = scratch.CreateSubdirectory("Ros2ForUnity");
                const string metadata = "metadata_ros2_for_unity.xml";
                File.Copy(Path.Combine(packaged, metadata), Path.Combine(layout.FullName, metadata));
                var ros2cs = System.Xml.Linq.XDocument.Load(Path.Combine(packaged, "metadata_ros2cs.xml"));
                ros2cs.Root.Element("standalone").Value = "0";
                ros2cs.Save(Path.Combine(layout.FullName, "metadata_ros2cs.xml"));
                assets.SetValue(null, scratch.FullName);
                var environment = host.GetType("ROS2.Environment", true);
                var set = environment.GetMethod("SetEnvironmentVariable").CreateDelegate<Action<string, string>>();
                var get = environment.GetMethod("GetEnvironmentVariable").CreateDelegate<Func<string, string>>();
                set("ROS_DISTRO", distro);
                set("RMW_IMPLEMENTATION", "rmw_external");
                var runtime = host.GetType("ROS2.ROS2ForUnity", true);
                using (var context = (IDisposable)Activator.CreateInstance(runtime, true))
                {
                    Assert.False((bool)runtime.GetMethod("IsStandalone").Invoke(context, null));
                    Assert.True((bool)runtime.GetMethod("Ok").Invoke(context, null));
                    Assert.Equal("rmw_external", get("RMW_IMPLEMENTATION"));
                    Assert.Null(get("R2FU_STANDALONE_ROS_DISTRO_OWNER_PID"));
                }
                Assert.Equal(1, (int)host.GetType("ROS2.Ros2cs", true).GetField("Releases").GetValue(null));
            }
            finally
            {
                scratch.Delete(true);
            }
        }

        private static Assembly CompilePackagedContext(string distro)
        {
            var runtime = Path.Combine(TestSources.RepoRoot, "Packages", "dev.unity2foxglove.ros2forunity.runtime." + distro + ".win64", "Runtime");
            var scripts = Path.Combine(runtime, "Ros2ForUnity", "Scripts");
            var sources = new[] {
                File.ReadAllText(Path.Combine(scripts, "ROS2ForUnity.cs")),
                File.ReadAllText(Path.Combine(scripts, "Decomposed", "ROS2ForUnity", "ROS2ForUnity.Lifecycle.cs")),
                PackagedR2fuProbeSources.Context
            };
            var assembly = CompilePackagedRuntimeProbe("PackagedContext_" + distro, sources);
            assembly.GetType("UnityEngine.Application", true).GetField("streamingAssetsPath").SetValue(null, runtime);
            return assembly;
        }

        private static Assembly CompilePackagedRuntimeProbe(string name, params string[] sources)
        {
            var compilation = CSharpCompilation.Create(name,
                sources.Select(source => CSharpSyntaxTree.ParseText(source)), TrustedPlatformReferences(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var image = new MemoryStream();
            var emitted = compilation.Emit(image);
            Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
            return Assembly.Load(image.ToArray());
        }

        private static MetadataReference[] TrustedPlatformReferences()
        {
            var trustedAssemblies = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
            Assert.False(string.IsNullOrEmpty(trustedAssemblies));
            return trustedAssemblies
                .Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path))
                .ToArray();
        }

        private static void AssertRos2WarningThrottle(string path)
        {
            var source = TestSources.Text(path);
            var assembly = PackagedRosClockTests.CompileInstalledClock(path, source);
            var type = assembly.GetType("ROS2." + Path.GetFileNameWithoutExtension(path), true);
            using var clock = (IDisposable)Activator.CreateInstance(type);
            var read = type.GetMethod("GetTime").CreateDelegate<PackagedRosClockTests.TryReadClock>(clock);
            var available = assembly.GetType("ROS2.Ros2cs", true).GetField("Available");
            var warnings = assembly.GetType("UnityEngine.Debug", true).GetField("Warnings");
            Assert.False(read(out var seconds, out var nanos));
            Assert.Equal((0, 0u), (seconds, nanos));
            Assert.False(read(out _, out _));
            Assert.Equal(1, (int)warnings.GetValue(null));
            available.SetValue(null, true);
            Assert.True(read(out seconds, out nanos));
            Assert.Equal((1700000000, 125000000u), (seconds, nanos));
            available.SetValue(null, false);
            Assert.False(read(out _, out _));
            Assert.False(read(out _, out _));
            Assert.Equal(2, (int)warnings.GetValue(null));
        }

        private static void AssertCleanupClearsPublisherAfterNativeRemoval(string source)
        {
            var root = ParseR2fuRuntimeSource(source);
            var removeBranch = root.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(branch =>
                    branch.Condition is PrefixUnaryExpressionSyntax neg
                    && neg.IsKind(SyntaxKind.LogicalNotExpression)
                    && neg.Operand.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                        .Any(c => GetReviewInvokedMethodName(c) == "RemovePublisher"));
            Assert.NotNull(removeBranch);
            var earlyReturn = removeBranch.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>()
                .FirstOrDefault(r => r.Expression == null);
            Assert.NotNull(earlyReturn);
            var clearPublisher = root.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                .FirstOrDefault(a =>
                    a.SpanStart > earlyReturn.SpanStart
                    && SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("_publisher"))
                    && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("null")));
            Assert.NotNull(clearPublisher);
        }

        private static readonly string[] RuntimeDistros = { "humble", "jazzy", "lyrical" };

        private static string RuntimeSource(string distro, string file)
            => TestSources.Text(
                "Packages/dev.unity2foxglove.ros2forunity.runtime." + distro +
                ".win64/Runtime/Ros2ForUnity/Scripts/" + file);

        private static void AssertTimeoutRetainsOwner(string source, string shutdownSignature)
        {
            var root = CSharpSyntaxTree.ParseText(source).GetRoot();
            var shutdownName = shutdownSignature.Split('(')[0].Split(' ').Last();
            var shutdown = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == shutdownName && m.ParameterList.Parameters.Count == 0);
            var failureBranch = shutdown.DescendantNodes().OfType<IfStatementSyntax>()
                .FirstOrDefault(branch => SyntaxFactory.AreEquivalent(
                    branch.Condition,
                    SyntaxFactory.ParseExpression("!executorStopped")));
            Assert.NotNull(failureBranch);

            var retainedLiteral = failureBranch.Statement.DescendantNodesAndSelf().OfType<LiteralExpressionSyntax>()
                .FirstOrDefault(lit => lit.IsKind(SyntaxKind.StringLiteralExpression)
                    && HasReadmeSubstring(lit.Token.ValueText, "native ownership remains active", StringComparison.Ordinal));
            var earlyReturn = failureBranch.Statement.DescendantNodesAndSelf().OfType<ReturnStatementSyntax>()
                .FirstOrDefault(r => retainedLiteral != null && r.SpanStart > retainedLiteral.SpanStart);
            var detach = shutdown.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(c => GetReviewInvokedMethodName(c) == "TryDetachRuntimeState");
            Assert.NotNull(retainedLiteral);
            Assert.NotNull(earlyReturn);
            Assert.True(detach == null || earlyReturn.SpanStart < detach.SpanStart);

            var quarantine = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(m => m.Identifier.ValueText == "QuarantineNodesAfterExecutorTimeout");
            Assert.False(quarantine.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("nodes.Clear()"))));
            Assert.False(quarantine.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("ros2csNodes.Clear()"))));
        }
    }
}
