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
        public void SourcedContextKeepsMiddlewareFromItsExternalInstallation(string distro)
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
            const string host = @"
using System;
using System.Collections.Generic;
namespace UnityEngine {
    public enum RuntimePlatform { LinuxEditor, LinuxPlayer, WindowsEditor, WindowsPlayer }
    public static class Application {
        public static RuntimePlatform platform => RuntimePlatform.LinuxPlayer;
        public static bool isEditor => false;
        public static string streamingAssetsPath;
        public static string dataPath => streamingAssetsPath;
        public static void Quit(int code) { }
    }
    public static class Debug {
        public static void Log(object value) { }
        public static void LogWarning(object value) { }
        public static void LogError(object value) { }
        public static void LogException(Exception error) { }
    }
}
namespace ROS2 {
    public static class Environment {
        private static readonly Dictionary<string,string> values = new Dictionary<string,string>();
        public static void SetEnvironmentVariable(string key, string value) => values[key] = value;
        public static string GetEnvironmentVariable(string key) => values.TryGetValue(key, out var value) ? value : null;
    }
    public enum NativeReleaseResult { AlreadyReleased, Succeeded, RetryableFailure, TerminalFailure }
    public static class Ros2cs {
        public static int Initializations, Releases;
        public static string Reported;
        public static volatile bool HoldNativeRelease;
        public static void Init() => Initializations++;
        public static bool Ok() => Initializations > Releases;
        public static string GetRMWImplementation() => Reported ?? Environment.GetEnvironmentVariable(""RMW_IMPLEMENTATION"");
        public static NativeReleaseResult TryShutdown(out Exception error) {
            error = null;
            if (HoldNativeRelease) return NativeReleaseResult.RetryableFailure;
            Releases++;
            return NativeReleaseResult.Succeeded;
        }
    }
    public static class GlobalVariables { public static string absolutePath, preloadLibraryName; public static bool preloadLibrary; }
    public enum LogLevel { ERROR, WARNING, INFO, DEBUG }
    public static class Ros2csLogger { public static LogLevel LogLevel; public static void SetCallback(LogLevel level, Action<string> callback) {} }
    public static class Ros2ForUnityNativePluginBootstrap {
        public static void SealNativeLibraryRegistration() {}
        public static void ResetNativeLibraryRegistration() {}
    }
    public static class ROS2UnityCore { public static void RetryPendingShutdownsOnCurrentThread() {} }
    public static class ROS2UnityComponent { public static bool StopAllExecutorsForRosShutdown() => true; }
}
";
            var sources = new[] {
                File.ReadAllText(Path.Combine(scripts, "ROS2ForUnity.cs")),
                File.ReadAllText(Path.Combine(scripts, "Decomposed", "ROS2ForUnity", "ROS2ForUnity.Lifecycle.cs")),
                host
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

        private static void AssertCleanupClearsPublisherAfterNativeRemoval(string source)
        {
            var remove = source.IndexOf("RemovePublisher", StringComparison.Ordinal);
            var clear = source.IndexOf("_publisher = null", remove, StringComparison.Ordinal);
            var guard = source.LastIndexOf("if (!", remove, StringComparison.Ordinal);
            var retry = source.IndexOf("return;", remove, StringComparison.Ordinal);
            Assert.True(remove >= 0 && guard >= 0 && guard < remove && retry > remove && retry < clear);
        }

        private static readonly string[] RuntimeDistros = { "humble", "jazzy", "lyrical" };

        private static string RuntimeSource(string distro, string file)
            => TestSources.Text(
                "Packages/dev.unity2foxglove.ros2forunity.runtime." + distro +
                ".win64/Runtime/Ros2ForUnity/Scripts/" + file);

        private static void AssertTimeoutRetainsOwner(string source, string shutdownSignature)
        {
            var shutdown = TestSources.ExtractMethod(source, shutdownSignature);
            var failure = shutdown.IndexOf("if (!executorStopped)", StringComparison.Ordinal);
            Assert.True(failure >= 0);

            var retained = shutdown.IndexOf("native ownership remains active", StringComparison.Ordinal);
            var earlyReturn = shutdown.IndexOf("return;", failure, StringComparison.Ordinal);
            var detach = shutdown.IndexOf("TryDetachRuntimeState", StringComparison.Ordinal);
            var quarantine = TestSources.ExtractMethod(source, "private void QuarantineNodesAfterExecutorTimeout()");

            Assert.True(retained > failure);
            Assert.True(earlyReturn > retained);
            Assert.True(detach < 0 || earlyReturn < detach);
            Assert.DoesNotContain("nodes.Clear();", quarantine, StringComparison.Ordinal);
            Assert.DoesNotContain("ros2csNodes.Clear();", quarantine, StringComparison.Ordinal);
        }
    }
}
