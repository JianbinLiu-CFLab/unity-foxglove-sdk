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

using Unity.FoxgloveSDK.UnitTests.Harness;
using static Unity.FoxgloveSDK.UnitTests.Ros2ForUnity.TerunNativeNodeReleaseTests;
using static Unity.FoxgloveSDK.UnitTests.Ros2ForUnity.R2fuRuntimeNodeOwnershipTests;

namespace Unity.FoxgloveSDK.UnitTests.Ros2ForUnity
{



public sealed partial class NativeNodeDisposalTests
    {
        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void RuntimeShutdownBlocksAcquisitionUntilNativeRollbackCompletes(string distro)
        {
            var host = CompilePackagedContext(distro);
            var runtime = host.GetType("ROS2.ROS2ForUnity", true);
            var native = host.GetType("ROS2.Ros2cs", true);
            var initCalls = native.GetField("Initializations");
            var releases = native.GetField("Releases");
            var hold = native.GetField("HoldNativeRelease");
            var report = native.GetField("Reported");
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var retry = runtime.GetMethod("RetryPendingNativeShutdown", flags);
            var result = runtime.GetProperty("LastContextShutdownResult", flags);
            report.SetValue(null, "rmw_unbundled");
            hold.SetValue(null, true);
            try
            {
                var failedInit = Assert.Throws<TargetInvocationException>(() => Activator.CreateInstance(runtime, true));
                Assert.Contains("rmw_unbundled", failedInit.InnerException.Message, StringComparison.Ordinal);
                Assert.Equal("RetryableFailure", result.GetValue(null).ToString());
                report.SetValue(null, null);
                var blocked = Assert.Throws<TargetInvocationException>(() => Activator.CreateInstance(runtime, true));
                Assert.IsType<InvalidOperationException>(blocked.InnerException);
                Assert.Equal(1, (int)initCalls.GetValue(null));
                Assert.Equal(0, (int)releases.GetValue(null));
            }
            finally
            {
                hold.SetValue(null, false);
                retry.Invoke(null, null);
            }
            Assert.True(System.Threading.SpinWait.SpinUntil(
                () => result.GetValue(null).ToString() == "Succeeded", TimeSpan.FromSeconds(5)));
            Assert.Equal(1, (int)releases.GetValue(null));
            using (var fresh = (IDisposable)Activator.CreateInstance(runtime, true))
                Assert.True((bool)runtime.GetMethod("Ok").Invoke(fresh, null));
            Assert.Equal(2, (int)releases.GetValue(null));
        }

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void MechanicalLifecycleSplitKeepsInitializersAndTypeMetadataInTheFacade(string distro)
        {
            var scripts = Path.Combine(TestSources.RepoRoot, "Packages",
                "ros2",
                "runtimes",
                "dev.terun.ros2.runtime." + distro + ".win64", "Runtime", "Ros2ForUnity", "Scripts");
            var path = Path.Combine(scripts, "ROS2ForUnity.cs");
            var section = Path.Combine(scripts, "ROS2ForUnity.Lifecycle.cs");
            foreach (var symbols in new[] { new[] { "UNITY_EDITOR", "UNITY_EDITOR_WIN" }, new[] { "UNITY_STANDALONE_WIN" } })
            {
                var options = new CSharpParseOptions(preprocessorSymbols: symbols);
                var facade = CSharpSyntaxTree.ParseText(File.ReadAllText(path), options).GetCompilationUnitRoot();
                var lifecycle = CSharpSyntaxTree.ParseText(File.ReadAllText(section), options).GetCompilationUnitRoot();
                Assert.Empty(facade.GetDiagnostics());
                Assert.Empty(lifecycle.GetDiagnostics());
                Assert.Equal(facade.Usings.Select(u => u.ToString()), lifecycle.Usings.Select(u => u.ToString()));
                var part = lifecycle.DescendantNodes().OfType<ClassDeclarationSyntax>().Single();
                Assert.Equal("ROS2ForUnity", part.Identifier.Text);
                Assert.Null(part.BaseList);
                Assert.Empty(part.AttributeLists);
                Assert.Equal("AcquireContextOwner", Assert.IsType<MethodDeclarationSyntax>(part.Members.First()).Identifier.Text);
                Assert.All(part.Members, member => Assert.True(member is MethodDeclarationSyntax
                    || member is ConstructorDeclarationSyntax ctor && !ctor.Modifiers.Any(token => token.Text == "static")
                    || member is PropertyDeclarationSyntax property && property.Initializer == null
                        && property.AccessorList.Accessors.All(accessor => accessor.Body != null)));
                var main = facade.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(type => type.Identifier.Text == "ROS2ForUnity");
                Assert.Contains(main.Members.OfType<FieldDeclarationSyntax>(),
                    field => field.Declaration.Variables.Any(variable => variable.Identifier.Text == "initMutex" && variable.Initializer != null));
            }
        }

        [Fact]
        public void RuntimeAndPublisherDocsDeclareProcessAndMiddlewareContracts()
        {
            foreach (var distro in RuntimeDistros)
            {
                var readme = TestSources.Text(
                    "Packages/ros2/runtimes/dev.terun.ros2.runtime." + distro + ".win64/README.md");
                Assert.True(HasReadmeSubstring(readme, "process-wide", StringComparison.OrdinalIgnoreCase));
                var normalizedReadme = readme.Replace("\r", " ").Replace("\n", " ");
                Assert.True(HasReadmeSubstring(normalizedReadme, "restart Unity", StringComparison.OrdinalIgnoreCase));
                Assert.True(HasReadmeSubstring(readme, "RMW_IMPLEMENTATION", StringComparison.Ordinal));
                Assert.True(HasReadmeSubstring(readme, "ROS_DISTRO", StringComparison.Ordinal));
            }

        }

        [Fact]
        public void NativeBridgeCleanupRetainsFailedHandlesForRetry()
        {
            var camera = TestSources.Text(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityCameraNativeBridge.cs");

            foreach (var child in new[]
                     {
                         "Ros2ForUnityCameraInfoBinding.cs",
                         "Ros2ForUnityCameraRawImageBinding.cs",
                         "Ros2ForUnityCameraCompressedImageBinding.cs"
                     })
            {
                var source = TestSources.Text(
                    "Packages/ros2/dev.terun.ros2.native/Runtime/Native/" + child);
                var syntax = ParseR2fuRuntimeSource(source);
                Assert.True(syntax.DescendantNodes().OfType<IdentifierNameSyntax>()
                    .Any(id => id.Identifier.ValueText == "CleanupComplete"));
                Assert.True(syntax.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("CleanupNode()"))));
                AssertCleanupClearsPublisherAfterNativeRemoval(source);
            }

            foreach (var bridge in new[]
                     {
                         "Ros2ForUnityTransformNativeBridge.cs",
                         "Ros2ForUnityImuNativeBridge.cs"
                     })
            {
                var source = TestSources.Text(
                    "Packages/ros2/dev.terun.ros2.native/Runtime/Native/" + bridge);
                var syntax = ParseR2fuRuntimeSource(source);
                Assert.True(syntax.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(c => GetReviewInvokedMethodName(c) == "TryDispose"));
                Assert.True(syntax.DescendantNodes().OfType<IdentifierNameSyntax>()
                    .Any(id => id.Identifier.ValueText == "TryRemoveNode"));
                AssertCleanupClearsPublisherAfterNativeRemoval(source);
            }

            var pointCloud = TestSources.Text(
                "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.cs");

            foreach (var bridge in new[]
                     {
                         camera,
                         TestSources.Text(
                             "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityImuNativeBridge.cs"),
                         TestSources.Text(
                             "Packages/ros2/dev.terun.ros2.native/Runtime/Native/Ros2ForUnityTransformNativeBridge.cs"),
                         pointCloud
                     })
            {
                var bridgeRoot = ParseR2fuRuntimeSource(bridge);
                var beginShutdown = bridgeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Single(m => m.Identifier.ValueText == "BeginShutdown" && m.ParameterList.Parameters.Count == 0);
                Assert.False(beginShutdown.DescendantNodes().OfType<IfStatementSyntax>()
                    .Any(branch => SyntaxFactory.AreEquivalent(branch.Condition, SyntaxFactory.ParseExpression("_isStopping"))));
                Assert.True(beginShutdown.DescendantNodes().OfType<AssignmentExpressionSyntax>()
                    .Any(a => SyntaxFactory.AreEquivalent(a.Left, SyntaxFactory.ParseExpression("_isStopping"))
                        && SyntaxFactory.AreEquivalent(a.Right, SyntaxFactory.ParseExpression("true"))));
                Assert.True(beginShutdown.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("ClearBindings()"))));
                var onDestroy = bridgeRoot.DescendantNodes().OfType<MethodDeclarationSyntax>()
                    .Single(m => m.Identifier.ValueText == "OnDestroy" && m.ParameterList.Parameters.Count == 0);
                Assert.True(onDestroy.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(c => SyntaxFactory.AreEquivalent(c, SyntaxFactory.ParseExpression("BeginShutdown()"))));
            }

        }

        internal static SyntaxNode ParseR2fuRuntimeSource(string source)
            => CSharpSyntaxTree.ParseText(
                source,
                CSharpParseOptions.Default.WithPreprocessorSymbols("UNITY2FOXGLOVE_ROS2_FOR_UNITY")).GetRoot();

        internal static bool HasReadmeSubstring(string haystack, string needle, StringComparison comparison)
        {
            if (string.IsNullOrEmpty(needle) || haystack.Length < needle.Length)
                return false;
            for (var i = 0; i <= haystack.Length - needle.Length; i++)
            {
                if (string.Compare(haystack, i, needle, 0, needle.Length, comparison) == 0)
                    return true;
            }
            return false;
        }
    }
}
