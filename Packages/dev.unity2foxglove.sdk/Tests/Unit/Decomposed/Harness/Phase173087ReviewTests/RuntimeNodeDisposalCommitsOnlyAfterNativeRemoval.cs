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

        [Fact]
        public void EditorPathRestoresAddonBeforeRuntimeEnvironmentLease()
        {
            var guard = TestSources.Text(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimePlayModeGuard.cs");
            var addonRestore = guard.IndexOf("RestoreEditorProcessPath", StringComparison.Ordinal);
            var runtimeRestore = guard.IndexOf("Ros2ForUnityRuntimeSelection.RestoreProcessEnvironment", StringComparison.Ordinal);
            Assert.True(addonRestore >= 0 && runtimeRestore > addonRestore);
            Assert.Contains("if (!TryRestoreEditorProcessPath())", guard, StringComparison.Ordinal);
            Assert.Contains("private static bool RestoreEditorProcessEnvironment()", guard, StringComparison.Ordinal);
            Assert.Contains("var restored = Ros2ForUnityRuntimeSelection.RestoreProcessEnvironment();", guard, StringComparison.Ordinal);
            Assert.Contains("SessionState.SetBool(EnvironmentRestorePendingKey, !restored);", guard, StringComparison.Ordinal);
            Assert.Contains(
                "if (!RestoreEditorProcessEnvironment())\n                ScheduleEnvironmentRestoreRetry();",
                guard,
                StringComparison.Ordinal);
            Assert.Contains("return restored;", guard, StringComparison.Ordinal);
            Assert.Contains("return result is bool restored ? restored : true;", guard, StringComparison.Ordinal);
            var runtimeSelection = TestSources.Text(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs");
            Assert.Contains("Apply(pair.Key, current);", runtimeSelection, StringComparison.Ordinal);
            Assert.Contains("restorePending = true;", runtimeSelection, StringComparison.Ordinal);
            Assert.Contains("if (!IsNativeRuntimeShutdownReady())", guard, StringComparison.Ordinal);
            var bootstrap = TestSources.Text(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2CustomTypesupportNativePluginBootstrap.cs");
            Assert.Contains("_wputenv_s(\"PATH\", value ?? string.Empty)", bootstrap, StringComparison.Ordinal);
            Assert.Contains("private static bool processPathRestorePending;", bootstrap, StringComparison.Ordinal);
            Assert.Contains("SetProcessPathNative(pendingRestorePath);", bootstrap, StringComparison.Ordinal);
            Assert.Contains("SetProcessPathNative(currentPath);", bootstrap, StringComparison.Ordinal);
            Assert.Contains("var remainingOwned = new HashSet<string>", bootstrap, StringComparison.Ordinal);
            Assert.Contains("if (remainingOwned.Remove(entry.Trim()))", bootstrap, StringComparison.Ordinal);
            Assert.Contains("restoredPath = kept.Count == 0 ? string.Empty", bootstrap, StringComparison.Ordinal);
            Assert.Contains("if (TryRemoveOwnedPathEntries(currentPath, out targetPath))", bootstrap, StringComparison.Ordinal);

            var selection = TestSources.Text(
                "Packages/dev.unity2foxglove.ros2forunity/Editor/Ros2ForUnityRuntimeSelection.cs");
            Assert.Contains("private static bool restorePending;", selection, StringComparison.Ordinal);
            Assert.Contains("editor environment lease is still pending cleanup", selection, StringComparison.Ordinal);
            Assert.Contains("internal bool HasApplied;", selection, StringComparison.Ordinal);
            Assert.Contains("var hadApplied = entry.HasApplied;", selection, StringComparison.Ordinal);
            Assert.Contains("entry.HasApplied = hadApplied;", selection, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("humble")]
        [InlineData("jazzy")]
        [InlineData("lyrical")]
        public void MechanicalLifecycleSplitKeepsInitializersAndTypeMetadataInTheFacade(string distro)
        {
            var scripts = Path.Combine(TestSources.RepoRoot, "Packages",
                "dev.unity2foxglove.ros2forunity.runtime." + distro + ".win64", "Runtime", "Ros2ForUnity", "Scripts");
            var path = Path.Combine(scripts, "ROS2ForUnity.cs");
            var section = Path.Combine(scripts, "Decomposed", "ROS2ForUnity", "ROS2ForUnity.Lifecycle.cs");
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
                    "Packages/dev.unity2foxglove.ros2forunity.runtime." + distro + ".win64/README.md");
                Assert.Contains("process-wide", readme, StringComparison.OrdinalIgnoreCase);
                var normalizedReadme = readme.Replace("\r", " ").Replace("\n", " ");
                Assert.Contains("restart Unity", normalizedReadme, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("RMW_IMPLEMENTATION", readme, StringComparison.Ordinal);
                Assert.Contains("ROS_DISTRO", readme, StringComparison.Ordinal);
            }

            var publisher = TestSources.Text(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/IUnity2FoxgloveRos2Publisher.cs");
            Assert.Contains("middleware accepted", publisher, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("does not mean", publisher, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("subscriber", publisher, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void NativeBridgeCleanupRetainsFailedHandlesForRetry()
        {
            var camera = TestSources.Text(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCameraNativeBridge.cs");
            Assert.Contains("existing.TryDispose()", camera, StringComparison.Ordinal);
            Assert.Contains("bindings[key].TryDispose()", camera, StringComparison.Ordinal);
            Assert.Contains("RemoveCompleted", camera, StringComparison.Ordinal);
            var cameraBase = TestSources.Text(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityCameraBindingBase.cs");
            var cameraTryDispose = TestSources.ExtractMethod(cameraBase, "internal bool TryDispose()");
            Assert.Contains("catch (Exception ex)", cameraTryDispose, StringComparison.Ordinal);

            foreach (var child in new[]
                     {
                         "Ros2ForUnityCameraInfoBinding.cs",
                         "Ros2ForUnityCameraRawImageBinding.cs",
                         "Ros2ForUnityCameraCompressedImageBinding.cs"
                     })
            {
                var source = TestSources.Text(
                    "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/" + child);
                Assert.Contains("CleanupComplete", source, StringComparison.Ordinal);
                Assert.Contains("CleanupNode();", source, StringComparison.Ordinal);
                AssertCleanupClearsPublisherAfterNativeRemoval(source);
            }

            foreach (var bridge in new[]
                     {
                         "Ros2ForUnityTransformNativeBridge.cs",
                         "Ros2ForUnityImuNativeBridge.cs"
                     })
            {
                var source = TestSources.Text(
                    "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/" + bridge);
                Assert.Contains("TryDispose()", source, StringComparison.Ordinal);
                Assert.Contains("TryRemoveNode", source, StringComparison.Ordinal);
                AssertCleanupClearsPublisherAfterNativeRemoval(source);
            }

            var pointCloud = TestSources.Text(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityPackedPointCloudBridge.cs");
            Assert.Contains("TryDispose()", pointCloud, StringComparison.Ordinal);
            Assert.Contains("if (!publishersRemoved)\n                    return;", pointCloud.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
            Assert.Contains("if (!_node.RemovePublisher", pointCloud, StringComparison.Ordinal);
            Assert.Contains("TryRemoveNode", pointCloud, StringComparison.Ordinal);

            foreach (var bridge in new[]
                     {
                         camera,
                         TestSources.Text(
                             "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityImuNativeBridge.cs"),
                         TestSources.Text(
                             "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/Ros2ForUnityTransformNativeBridge.cs"),
                         pointCloud
                     })
            {
                var beginShutdown = TestSources.ExtractMethod(bridge, "private void BeginShutdown()");
                Assert.DoesNotContain("if (_isStopping)", beginShutdown, StringComparison.Ordinal);
                Assert.Contains("_isStopping = true;", beginShutdown, StringComparison.Ordinal);
                Assert.Contains("ClearBindings();", beginShutdown, StringComparison.Ordinal);
                var onDestroy = TestSources.ExtractMethod(bridge, "private void OnDestroy()");
                Assert.Contains("BeginShutdown();", onDestroy, StringComparison.Ordinal);
            }

            var subscriptionHub = TestSources.Text(
                "Packages/dev.unity2foxglove.ros2forunity/Runtime/Native/FoxRun/FoxRunRos2SubscriptionHub.cs");
            var stop = TestSources.ExtractMethod(subscriptionHub, "private void StopBindingsAndNode()");
            var success = stop.IndexOf("if (cleanupComplete && hostReleased)", StringComparison.Ordinal);
            var clearRuntime = stop.IndexOf("_ros2Unity = null", success, StringComparison.Ordinal);
            Assert.True(success >= 0 && clearRuntime > success);
        }
    }
}
